// TRAZA · plano de Arquitectura (03-12-2026): la arquitectura de HISTORIAN03 dibujada como un plano de red DESCENDENTE.
// Arriba el Historian; debajo, una zona por nodo IDAS (una por central) con sus drivers (IOServers), sus topics (casi siempre
// un PLC o un medidor) y los equipos y sensores cargados a mano. SVG propio, sin librerías: íconos del portal, conexiones
// animadas (el dato «subiendo» al Historian), zoom con la rueda, arrastre para mover y clic para elegir un nodo (el panel
// de detalle de la vista sigue igual). Con «Todas» los topics se abren por driver; con una central, todo abierto.
import { esc, fmt } from "../comun.js";
import { trazos } from "../iconos.js";

const W = 150, H = 54, SX = 166, SY = 104;           // tamaño de cada nodo y separación entre columnas y niveles
const TIPO = {
  h: { ic: "historian", c: "#534AB7" }, idas: { ic: "servidor", c: "#0F6E56" }, io: { ic: "enchufe", c: "#1D9E75" },
  topic: { ic: "plc", c: "#D85A30" }, equipo: { ic: "equipo", c: "#5F5E5A" }, sensor: { ic: "sensor", c: "#3B6D11" }, mdas: { ic: "scada", c: "#7F77DD" },
};
// Nodos IDAS sin tags hoy (dato del responsable, 03-12-2026): sus PLC los lee HISTORIAN03 directo.
const CONOCIDOS = { "172.21.51.1": "Chocosuela", "172.21.52.1": "Chocosuela", "172.21.53.1": "Chocosuela" };
const NS = "http://www.w3.org/2000/svg";

/* Arma el árbol a dibujar según la central elegida y lo que esté abierto. */
function armar({ mapa, idx, central, abiertos, topicsVisibles }) {
  const topics = topicsVisibles();
  const deTopic = new Set(topics.map(t => t.clave));
  const enCentral = central !== "";
  const hijosEq = (topic, padre) => mapa.equipos.filter(e => padre == null ? e.topic === topic && e.padre == null : e.padre === padre).sort((a, b) => a.nombre.localeCompare(b.nombre));
  const equipo = e => ({ id: "equipo:" + e.id, tipo: e.clase === "sensor" ? "sensor" : "equipo", t: e.nombre, s: e.tipo, n: e.tags,
    hijos: hijosEq(null, e.id).map(equipo) });
  const raiz = { id: "historian", tipo: "h", t: "HISTORIAN03", s: "172.23.102.194 · guarda todo", hijos: [] };
  for (const d of [...mapa.idas].sort((a, b) => (a.nombre === "HISTORIAN03") - (b.nombre === "HISTORIAN03") || (a.equipo || a.nombre).localeCompare(b.equipo || b.nombre))) {
    const ios = mapa.ioservers.filter(x => x.idas === d.clave);
    const ts = mapa.topics.filter(t => ios.some(x => x.clave === t.ioserver));
    const vis = ts.filter(t => deTopic.has(t.clave));
    if (enCentral && !vis.length) continue;
    const tags = (enCentral ? vis : ts).reduce((a, t) => a + t.tags, 0);
    const cen = Object.entries(ts.reduce((m, t) => (t.central && t.tags && (m[t.central] = (m[t.central] || 0) + t.tags), m), {})).sort((a, b) => b[1] - a[1]).map(x => x[0]);
    const local = d.nombre === "HISTORIAN03", mdas = /MDAS/i.test(d.nombre), sistema = /System/i.test(d.nombre);
    if (sistema && !tags) continue;   // el nodo interno del Historian no aporta nada al plano
    const zona = local ? (enCentral ? central + " · leída directo por HISTORIAN03" : "Drivers locales de HISTORIAN03") : mdas ? "Escritura directa" : (cen.join(" · ") || CONOCIDOS[d.equipo] || "Sin tags");
    const nodo = { id: "idas:" + d.clave, tipo: mdas ? "mdas" : "idas", zona, vacio: !tags,
      t: local ? "Drivers locales" : mdas ? "MDAS" : "IDAS " + (cen[0] || CONOCIDOS[d.equipo] || ""), s: local ? "corren en HISTORIAN03" : mdas ? "System Platform (SCADA)" : d.equipo || d.nombre, n: tags, hijos: [] };
    for (const io of ios.sort((a, b) => (a.aplicacion || "").localeCompare(b.aplicacion || ""))) {
      const tio = (enCentral ? vis : ts).filter(t => t.ioserver === io.clave && (t.tags > 0 || enCentral));
      if (!tio.length) continue;   // drivers sin topics con tags: no aportan al plano (quedan en la lista)
      const abierto = enCentral || abiertos.has("io:" + io.clave);
      const nio = { id: "io:" + io.clave, tipo: "io", t: io.aplicacion || io.nombre, s: DRIVER_CORTO[io.aplicacion] || "driver", n: tio.reduce((a, t) => a + t.tags, 0),
        ocultos: abierto ? 0 : tio.length, hijos: [] };
      if (abierto) for (const t of tio) nio.hijos.push({ id: "topic:" + t.clave, tipo: "topic", t: t.nombre, s: `${fmt(t.tags)} tags${t.malos ? ` · ${fmt(t.malos)} con problemas` : ""}`, malos: t.malos,
        hijos: enCentral || abiertos.has("topic:" + t.clave) ? hijosEq(t.clave, null).map(equipo) : [], ocultos: enCentral || abiertos.has("topic:" + t.clave) ? 0 : hijosEq(t.clave, null).length });
      nodo.hijos.push(nio);
    }
    raiz.hijos.push(nodo);
  }
  return raiz;
}
const DRIVER_CORTO = { SIDIR: "Siemens S7", MBTCP: "Modbus TCP", DASMBTCP: "Modbus TCP", Gateway: "OPC UA · Kepware", InSQL_Manual_Data: "datos manuales", InSQL_MDAS: "System Platform", SysDrv: "interno" };

/* Posiciones: árbol ordenado de arriba hacia abajo; cada hoja ocupa una columna y el padre queda centrado sobre sus hijos. */
function ubicar(raiz) {
  let col = 0; const todos = [];
  (function pos(n, prof, padre) {
    n.prof = prof; n.padre = padre; todos.push(n);
    if (!n.hijos.length) { n.x = col++ * SX; } else { n.hijos.forEach(h => pos(h, prof + 1, n)); n.x = (n.hijos[0].x + n.hijos[n.hijos.length - 1].x) / 2; }
    n.y = prof * SY;
  })(raiz, 0, null);
  return todos;
}

/* Las zonas (una por nodo IDAS) se acomodan en filas, como una cuadrícula, para que «Todas» se lea sin un renglón
   kilométrico. HISTORIAN03 va arriba a la izquierda; un tronco baja por la izquierda y una barra alimenta cada fila. */
function acomodar(raiz) {
  const todos = [raiz], filas = [];
  const anchoMax = Math.max(1500, ...raiz.hijos.map(d => { const t = ubicar(d); return Math.max(...t.map(n => n.x)) - Math.min(...t.map(n => n.x)) + W + 40; }));
  let fila = { x: 0, y: SY + 40, alto: 0, zonas: [] };
  for (const d of raiz.hijos) {
    const t = ubicar(d), x0 = Math.min(...t.map(n => n.x)), ancho = Math.max(...t.map(n => n.x)) - x0 + W + 40;
    const alto = Math.max(...t.map(n => n.y)) + H + 60;
    if (fila.zonas.length && fila.x + ancho > anchoMax) { filas.push(fila); fila = { x: 0, y: fila.y + fila.alto + 70, alto: 0, zonas: [] }; }
    for (const n of t) { n.x += fila.x - x0 + W / 2 + 20; n.y += fila.y; n.prof++; }
    d.padre = raiz; fila.zonas.push(d); fila.x += ancho + 36; fila.alto = Math.max(fila.alto, alto); todos.push(...t);
  }
  if (fila.zonas.length) filas.push(fila);
  raiz.x = W / 2 + 20; raiz.y = 0; raiz.prof = 0;
  return { todos, filas };
}

export function dibujarPlano(cont, opc) {
  const raiz = armar(opc), { todos, filas } = acomodar(raiz);
  const porId = Object.fromEntries(todos.map(n => [n.id, n]));
  const minX = Math.min(...todos.map(n => n.x)) - W / 2 - 60, maxX = Math.max(...todos.map(n => n.x)) + W / 2 + 30;
  const maxY = Math.max(...todos.map(n => n.y)) + H + 30;
  // Camino resaltado: el nodo elegido, sus antecesores y sus descendientes.
  const on = new Set();
  if (opc.sel && porId[opc.sel] && opc.sel !== "historian") {
    let x = porId[opc.sel]; while (x) { on.add(x.id); x = x.padre; }
    (function abajo(n) { on.add(n.id); n.hijos.forEach(abajo); })(porId[opc.sel]);
  }
  const est = n => on.size ? (on.has(n.id) ? " on" : " tenue") : "";
  const arista = (p, h) => { const y1 = p.y + H, y2 = h.y, ym = (y1 + y2) / 2;
    return `<path class="pl-arista${h.malos ? " mal" : ""}${est(h)}" d="M${h.x} ${y2} V${ym} H${p.x} V${y1}"/>`; };
  // Del Historian a cada zona: tronco por la izquierda y una barra por fila (en vez de una línea a cada IDAS cruzando el plano).
  const xt = raiz.x - W / 2 - 24, troncoFin = filas.length ? filas[filas.length - 1].y - 40 : raiz.y + H;
  const algunaOn = d => !on.size || on.has(d.id);
  const tronco = `<path class="pl-arista${on.size && !filas.some(f => f.zonas.some(d => on.has(d.id))) ? " tenue" : on.size ? " on" : ""}" d="M${raiz.x - W / 2} ${raiz.y + H / 2} H${xt} V${troncoFin}"/>`
    + filas.map(f => { const yb = f.y - 40, xf = Math.max(...f.zonas.map(d => d.x));
      return `<path class="pl-arista${on.size && !f.zonas.some(d => on.has(d.id)) ? " tenue" : on.size ? " on" : ""}" d="M${xt} ${yb} H${xf}"/>`
        + f.zonas.map(d => `<path class="pl-arista${on.size ? (algunaOn(d) ? " on" : " tenue") : ""}" d="M${d.x} ${yb} V${d.y}"/>`).join(""); }).join("");
  const zonas = raiz.hijos.map(d => {
    const hojas = []; (function f(n) { n.hijos.length ? n.hijos.forEach(f) : hojas.push(n); })(d);
    const x1 = Math.min(d.x, ...hojas.map(h => h.x)) - W / 2 - 12, x2 = Math.max(d.x, ...hojas.map(h => h.x)) + W / 2 + 12;
    const y2 = Math.max(...[d, ...hojas].map(h => h.y)) + H + 14;
    return `<g class="pl-zona${d.vacio ? " vacia" : ""}${est(d)}"><rect x="${x1}" y="${d.y - 30}" width="${x2 - x1}" height="${y2 - d.y + 30}" rx="14"/>
      <text x="${x1 + 12}" y="${d.y - 12}">${esc(d.zona)}</text></g>`;
  }).join("");
  const nodo = n => { const t = TIPO[n.tipo];
    return `<g class="pl-nodo${n.vacio ? " vacio" : ""}${opc.sel === n.id ? " sel" : ""}${est(n)}" data-n="${esc(n.id)}" transform="translate(${n.x - W / 2} ${n.y})" tabindex="0" role="button" aria-label="${esc(n.t)}">
      <rect class="pl-caja" width="${W}" height="${H}" rx="9"/>
      <rect x="8" y="${(H - 34) / 2}" width="34" height="34" rx="8" fill="${t.c}"/>
      <g transform="translate(13 ${(H - 34) / 2 + 5}) scale(1)" fill="none" stroke="#fff" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round">${trazos(t.ic)}</g>
      <text class="pl-t" x="50" y="${H / 2 - 5}">${esc(corto(n.t, 17))}</text>
      <text class="pl-s" x="50" y="${H / 2 + 11}">${esc(corto(n.s || "", 21))}</text>
      ${n.n != null && n.tipo !== "topic" ? `<g class="pl-cuenta" transform="translate(${W - 4} -7)"><rect x="-38" width="38" height="16" rx="8"/><text x="-19" y="11.5">${fmt(n.n)}</text></g>` : ""}
      ${n.malos ? `<circle class="pl-alerta" cx="${W - 6}" cy="6" r="5"><title>${fmt(n.malos)} tags con problemas de datos</title></circle>` : ""}
      ${n.ocultos ? `<g class="pl-abrir" data-abrir="${esc(n.id)}" transform="translate(${W / 2} ${H + 2})"><rect x="-34" width="68" height="18" rx="9"/><text y="12.5">+ ${fmt(n.ocultos)} ${n.tipo === "io" ? "topics" : "equipos"}</text></g>` : ""}
      ${n.tipo === "io" && !n.ocultos && n.hijos.length && opc.central === "" ? `<g class="pl-abrir" data-cerrar="${esc(n.id)}" transform="translate(${W / 2} ${H + 2})"><rect x="-22" width="44" height="18" rx="9"/><text y="12.5">cerrar</text></g>` : ""}
      <title>${esc(n.t)}${n.s ? " · " + esc(n.s) : ""}</title></g>`; };
  cont.innerHTML = `<div class="plano-barra">
      <span class="tenue">Rueda: acercar · arrastrar: mover · clic: ver el detalle${opc.central === "" ? " · «+ topics» abre un driver" : ""}</span>
      <span class="crece"></span>
      <button class="boton-icono borde" type="button" data-z="-1" aria-label="Alejar">−</button>
      <button class="boton-icono borde" type="button" data-z="1" aria-label="Acercar">+</button>
      <button class="boton" type="button" data-z="0">Ajustar</button></div>
    <svg class="plano" xmlns="${NS}" role="img" aria-label="Plano de la arquitectura de HISTORIAN03">
      <g class="pl-capa">${zonas}${tronco}${todos.filter(n => n.padre && n.padre !== raiz).map(n => arista(n.padre, n)).join("")}${todos.map(nodo).join("")}</g></svg>`;

  // Vista (zoom y desplazamiento) con viewBox; se conserva entre repintados mientras no cambie la central.
  const svg = cont.querySelector("svg.plano");
  const total = { x: minX, y: -44, w: maxX - minX, h: maxY + 44 };
  const clave = "traza-plano-vista:" + opc.central;
  let vb = JSON.parse(sessionStorage.getItem(clave) || "null") || ajustar();
  function ajustar() { const r = svg.getBoundingClientRect(), asp = (r.width || 900) / (r.height || 560);
    let w = total.w, h = total.h; if (w / h < asp) w = h * asp; else h = w / asp;
    return { x: total.x - (w - total.w) / 2, y: total.y - (h - total.h) / 2, w, h }; }
  const aplicar = () => { svg.setAttribute("viewBox", `${vb.x} ${vb.y} ${vb.w} ${vb.h}`); sessionStorage.setItem(clave, JSON.stringify(vb)); };
  const zoom = (f, cx, cy) => { const r = svg.getBoundingClientRect(); const px = vb.x + (cx ?? r.width / 2) / r.width * vb.w, py = vb.y + (cy ?? r.height / 2) / r.height * vb.h;
    const w = Math.min(Math.max(vb.w * f, 200), total.w * 4); const k = w / vb.w; vb = { x: px - (px - vb.x) * k, y: py - (py - vb.y) * k, w, h: vb.h * k }; aplicar(); };
  aplicar();
  svg.addEventListener("wheel", e => { e.preventDefault(); const r = svg.getBoundingClientRect(); zoom(e.deltaY > 0 ? 1.15 : 1 / 1.15, e.clientX - r.left, e.clientY - r.top); }, { passive: false });
  svg.addEventListener("pointerdown", e => { arrastre = { x: e.clientX, y: e.clientY, vb: { ...vb }, movio: false, svg }; });
  svg.addEventListener("pointermove", e => { const arr = arrastre; if (!arr || arr.svg !== svg) return; const dx = e.clientX - arr.x, dy = e.clientY - arr.y;
    if (!arr.movio && Math.hypot(dx, dy) < 4) return; arr.movio = true; svg.classList.add("moviendo");
    const r = svg.getBoundingClientRect(); vb = { ...arr.vb, x: arr.vb.x - dx / r.width * vb.w, y: arr.vb.y - dy / r.height * vb.h }; aplicar(); });
  svg.addEventListener("click", e => {
    if (arrastre?.movio) return;
    const ab = e.target.closest("[data-abrir],[data-cerrar]");
    if (ab) { e.stopPropagation(); return opc.alAlternar(ab.dataset.abrir || ab.dataset.cerrar, !!ab.dataset.abrir); }
    const g = e.target.closest(".pl-nodo"); if (g) opc.alElegir(g.dataset.n);
    else if (opc.sel) opc.alElegir("historian");
  });
  svg.addEventListener("keydown", e => { const g = e.target.closest(".pl-nodo"); if (g && (e.key === "Enter" || e.key === " ")) { e.preventDefault(); opc.alElegir(g.dataset.n); } });
  cont.querySelectorAll("[data-z]").forEach(b => b.onclick = () => { const z = +b.dataset.z; if (!z) { vb = ajustar(); aplicar(); } else zoom(z > 0 ? 1 / 1.3 : 1.3); });
}
const corto = (s, n) => s.length > n ? s.slice(0, n - 1) + "…" : s;
// Arrastre en curso (uno solo para toda la página): se suelta al levantar el botón, después del clic.
let arrastre = null;
addEventListener("pointerup", () => setTimeout(() => { arrastre?.svg.classList.remove("moviendo"); arrastre = null; }, 0));
