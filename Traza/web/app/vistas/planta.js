// TRAZA · Planta (03-12-2026): una unidad Francis de eje horizontal dibujada como la casa de máquinas, con TODOS sus tags
// en su lugar. Arriba HISTORIAN03, la PC del SCADA y la red de planta con los PLC; abajo la unidad: tubería, válvula,
// turbina, cojinetes DE y NDE, generador, transformador y medidor, y los auxiliares (HPU, lubricación, jacking oil,
// enfriamiento, AVR). Cada tag es un punto en la bandeja de su sistema, del color de su salud; clic en un punto abre su
// ficha y clic en un sistema muestra su lista abajo. Modelo: Doña Julia (pantallas del SCADA, 03-12-2026).
import { $, esc, fmt, api, chipSalud } from "../comun.js";
import { abrirFicha } from "../ficha.js";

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

let cache = {};
export async function dibujarPlanta(cont, det, { central, unidad, alUnidad }) {
  const cen = central && central !== "-" ? central : "CHDJ";
  cont.innerHTML = '<div class="cargando">Cargando los tags de la unidad…</div>';
  let tags = cache[cen];
  if (!tags) {
    tags = []; let p = 0, total = 1;
    while (tags.length < total && p < 20) { const r = await api(`/api/catalogo/tags?pagina=${p}&porPagina=500&estado=vigente&central=${encodeURIComponent(cen)}`); tags.push(...r.tags); total = r.total; p++; }
    cache[cen] = tags;
  }
  const unidades = [...new Set(tags.map(t => t.unidad).filter(Boolean))].sort();
  const un = unidades.includes(unidad) ? unidad : (unidades.find(u => /^U\d/.test(u)) || unidades[0]);
  const de = tags.filter(t => t.unidad === un).map(t => ({ ...t, txt: `${t.nombre} ${t.descripcion || ""}`.toUpperCase() }));
  const grupos = {}; for (const k of Object.keys(LUGAR)) grupos[k] = [];
  for (const t of de) { const r = REGLAS.find(([, f]) => f(t)); grupos[r[0]].push(t); }
  for (const k of Object.keys(grupos)) grupos[k].sort((a, b) => ORDEN_SALUD.indexOf(a.salud) - ORDEN_SALUD.indexOf(b.salud) || a.nombre.localeCompare(b.nombre));
  const peor = k => { const g = grupos[k]; return !g.length ? null : g.find(t => t.salud === "calidad_mala") ? "calidad_mala" : g.find(t => t.salud === "sin_actualizar") ? "sin_actualizar" : "ok"; };
  const malos = de.filter(t => t.salud !== "ok").length;

  // Bandeja de tags de un lugar: puntos de 9 px en filas, del color de su salud.
  const bandeja = k => {
    const [x, y, w, h] = LUGAR[k].n, g = grupos[k], paso = 11, porFila = Math.max(1, Math.floor((LUGAR[k].b === "derecha" ? 300 : w) / paso));
    const filas = Math.ceil(g.length / porFila), alto = filas * paso;
    const bx = LUGAR[k].b === "derecha" ? x + w + 12 : x, by = LUGAR[k].b === "arriba" ? y - 14 - alto : LUGAR[k].b === "abajo" ? y + h + 26 : y + 4;
    return g.map((t, i) => { const cx = bx + (i % porFila) * paso + 5, cy = by + Math.floor(i / porFila) * paso + 5;
      return `<circle class="pt-tag" data-tid="${esc(t.tid)}" cx="${cx}" cy="${cy}" r="4.2" fill="${SALUD[t.salud] || "#9ca3af"}"${t.excepcion ? ' stroke="#64748b" stroke-width="1.5"' : ""}><title>${esc(t.nombre)} · ${esc(t.descripcion || "")}</title></circle>`; }).join("");
  };
  const caja = k => { const [x, y, w, h] = LUGAR[k].n, p = peor(k);
    return `<g class="pt-sis" data-k="${k}"><rect class="pt-caja${p ? " " + p : ""}" x="${x}" y="${y}" width="${w}" height="${h}" rx="8"/>
      ${dibujo(k, x, y, w, h)}
      <text class="pt-t" x="${x + w / 2}" y="${y + h + (LUGAR[k].b === "abajo" ? 14 : 14)}" text-anchor="middle">${esc(LUGAR[k].t)} · ${fmt(grupos[k].length)}</text></g>`; };

  cont.innerHTML = `<div class="plano-barra">
      <span class="segmentos" role="radiogroup" aria-label="Unidad">${unidades.map(u => `<button type="button" data-u="${esc(u)}" class="${u === un ? "activo" : ""}">${esc(u)}</button>`).join("")}</span>
      <span class="tenue">${esc(cen)} · ${esc(un)} · ${fmt(de.length)} tags · ${fmt(malos)} con problemas · clic en un punto: su ficha · clic en un sistema: su lista</span>
      <span class="crece"></span><span class="pt-ley"><i style="background:${SALUD.ok}"></i>bien <i style="background:${SALUD.calidad_mala}"></i>calidad mala <i style="background:${SALUD.sin_actualizar}"></i>sin actualizar</span></div>
    <svg class="plano planta" viewBox="0 -10 1100 820" role="img" aria-label="Planta de ${esc(cen)} ${esc(un)} con sus tags">
      <g class="pt-franjas"><rect x="4" y="-6" width="1092" height="96" rx="10"/><rect x="4" y="96" width="1092" height="104" rx="10"/><rect x="4" y="206" width="1092" height="128" rx="10"/><rect x="4" y="340" width="1092" height="466" rx="10"/></g>
      <g class="pt-rot"><text x="16" y="14">Centro de datos</text><text x="16" y="116">Sala de control</text><text x="16" y="226">Red de planta</text><text x="16" y="360">Casa de máquinas · ${esc(un)}</text></g>
      <g class="pt-ctl"><path d="M550 84 V128"/><path d="M80 236 H1080"/><path d="M550 188 V236"/><path d="M115 236 V262"/><path d="M545 236 V262"/><path d="M880 236 V262"/>
        <path d="M115 318 V400 H300"/><path d="M880 318 V420 H700"/></g>
      ${PROCESO.map(([k, c, w, d, dash]) => `<path class="pt-proc" data-k="${k}" d="${d}" stroke="${c}" stroke-width="${w}"${dash ? ` stroke-dasharray="${dash}"` : ""}/>`).join("")}
      <g transform="translate(510 8)"><rect width="80" height="76" rx="6" fill="#1f2937"/><g fill="#374151"><rect x="8" y="8" width="64" height="13" rx="2"/><rect x="8" y="25" width="64" height="13" rx="2"/><rect x="8" y="42" width="64" height="13" rx="2"/></g><rect x="8" y="42" width="64" height="13" rx="2" fill="#4338ca"/></g>
      <text class="pt-t" x="604" y="44">HISTORIAN03 · 172.23.102.194</text>
      <g transform="translate(500 128)"><rect width="40" height="56" rx="4" fill="#374151"/><circle cx="9" cy="48" r="2.5" fill="#22c55e"/><rect x="52" y="4" width="62" height="42" rx="3" fill="#1f2937"/><rect x="56" y="8" width="54" height="32" fill="#0e7490"/><path d="M60 34l9-9 7 5 12-12 10 6" fill="none" stroke="#a7f3d0" stroke-width="1.4"/></g>
      <text class="pt-t" x="628" y="152">PC del SCADA · driver + IDAS + InTouch</text>
      ${plcDibujo(820, 262, "PLC de la unidad")}
      ${Object.keys(LUGAR).map(caja).join("")}
      ${Object.keys(LUGAR).map(bandeja).join("")}
    </svg>`;
  cont.querySelectorAll("[data-u]").forEach(b => b.onclick = () => alUnidad(b.dataset.u));
  const svg = cont.querySelector("svg.planta");
  svg.addEventListener("click", e => {
    const p = e.target.closest(".pt-tag"); if (p) return abrirFicha(p.dataset.tid);
    const s = e.target.closest(".pt-sis"); if (s) lista(det, s.dataset.k, grupos[s.dataset.k], cen, un);
  });
  svg.addEventListener("mouseover", e => { const s = e.target.closest(".pt-sis"); svg.querySelectorAll(".pt-proc").forEach(l => l.classList.toggle("on", !!s && l.dataset.k === s.dataset.k)); });
  lista(det, null, de, cen, un, grupos);
}

/* Lista de tags de un sistema (o el resumen de la unidad), en el panel de detalle de la vista. */
function lista(det, k, tags, cen, un, grupos) {
  if (!det) return;
  if (!k) {
    det.innerHTML = `<h2>${esc(cen)} · ${esc(un)}</h2><p class="suave">Cada punto del dibujo es un tag de la unidad, en el sistema al que pertenece y del color de su salud. «Sin ubicar» junta los tags que todavía no tienen un sistema claro (se corrigen en el Taller de nombres).</p>
      <div class="kpis compactos">${Object.entries(grupos).filter(([, g]) => g.length).map(([q, g]) => `<button type="button" class="kpi enlace-kpi" data-k="${q}"><div class="et">${esc(LUGAR[q].t)}</div><div class="n">${fmt(g.length)}</div></button>`).join("")}</div>`;
    det.querySelectorAll("[data-k]").forEach(b => b.onclick = () => lista(det, b.dataset.k, grupos[b.dataset.k], cen, un));
    return;
  }
  det.innerHTML = `<h2>${esc(LUGAR[k].t)} <span class="tenue">· ${esc(cen)} ${esc(un)} · ${fmt(tags.length)} tags</span></h2>
    ${tags.length ? `<table class="tabla"><thead><tr><th>Tag</th><th style="width:130px">Salud</th></tr></thead><tbody>
      ${tags.map(t => `<tr class="fila" data-tid="${esc(t.tid)}"><td><div class="nombre">${esc(t.nombre)}</div><div class="desc">${esc(t.descripcion || "Sin descripción")}</div></td><td>${chipSalud(t.salud)}</td></tr>`).join("")}</tbody></table>`
      : '<div class="vacio">Esta unidad no tiene tags de este sistema.</div>'}`;
  det.querySelectorAll("tr.fila").forEach(tr => tr.onclick = () => abrirFicha(tr.dataset.tid));
  det.scrollIntoView({ block: "nearest" });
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
