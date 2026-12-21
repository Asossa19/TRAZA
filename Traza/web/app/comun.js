// TRAZA · utilidades compartidas por el cascarón, la ficha y las vistas.
import { icono } from "./iconos.js";
export { icono };

export const $ = (sel, raiz = document) => raiz.querySelector(sel);
export const esc = s => String(s ?? "").replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
export const fmt = n => (n ?? 0).toLocaleString("es-CR");
export function fecha(iso, conHora = true) {
  if (!iso) return "—";
  const d = new Date(iso);
  return d.toLocaleDateString("es-CR", { day: "2-digit", month: "short", year: "numeric" }) + (conHora ? " " + d.toLocaleTimeString("es-CR", { hour: "2-digit", minute: "2-digit" }) : "");
}
export function hace(iso) {
  if (!iso) return "nunca";
  const m = Math.round((Date.now() - new Date(iso)) / 60000);
  if (m < 1) return "hace un momento"; if (m < 60) return `hace ${m} min`;
  const h = Math.round(m / 60); if (h < 48) return `hace ${h} h`;
  return `hace ${Math.round(h / 24)} días`;
}
/* Pedido al servidor de TRAZA. Con «cuerpo» envía JSON. 202 y 204 devuelven null. */
export async function api(url, { metodo = "GET", cuerpo } = {}) {
  let r;
  try {
    r = await fetch(url, { method: metodo, credentials: "same-origin", cache: "no-store",
      headers: cuerpo !== undefined ? { "Content-Type": "application/json" } : {}, body: cuerpo !== undefined ? JSON.stringify(cuerpo) : undefined });
  } catch { throw new Error("Sin conexión con el servidor de TRAZA."); }
  if (r.status === 202 || r.status === 204) return null;
  let j = null; try { j = await r.json(); } catch { }
  if (!r.ok) { const e = new Error((j && j.message) || `Error ${r.status}`); e.status = r.status; throw e; }
  return j;
}
export const GRAVEDAD = {
  critica: { nombre: "Crítica", color: "var(--critica)" }, alta: { nombre: "Alta", color: "var(--alta)" },
  media: { nombre: "Media", color: "var(--media)" }, baja: { nombre: "Baja", color: "var(--baja)" },
  taller: { nombre: "Taller", color: "var(--taller)" },
};
const SALUD = { ok: ["Bien", "bien"], calidad_mala: ["Calidad mala", "g-alta"], sin_actualizar: ["Sin actualizar", "g-media"], sin_dato: ["Sin dato", "g-critica"], excluido: ["No se revisa", ""] };
export const chipSalud = s => s && SALUD[s] ? `<span class="chip ${SALUD[s][1]}">${SALUD[s][0]}</span>` : "";
const ESTADO = { vigente: ["Vigente", "bien"], baja: ["De baja", "g-critica"], no_encontrado: ["Ficha sin tag", "g-media"], duplicado: ["Ficha duplicada", "g-media"], fusionado: ["Fusionado", "g-taller"] };
export const chipEstado = s => s && ESTADO[s] ? `<span class="chip ${ESTADO[s][1]}">${ESTADO[s][0]}</span>` : `<span class="chip">${esc(s || "sin revisar")}</span>`;
export const TIPO_ALERTA = { alta: "Alta", baja: "Baja", renombre: "Renombre", posible_renombre: "Posible renombre", configuracion: "Configuración", adquisicion: "Adquisición", salud: "Salud", trazabilidad: "Registro de actividad" };
export const CLASIF = { ficha: "De la ficha", auto: "Automática", manual: "Manual", sistema: "Sistema" };

/* Avisos breves abajo a la derecha. */
export function avisar(texto, tipo = "ok") {
  let pila = $("#avisos");
  if (!pila) { pila = document.createElement("div"); pila.id = "avisos"; document.body.append(pila); }
  const a = document.createElement("div"); a.className = "toast " + tipo; a.setAttribute("role", tipo === "error" ? "alert" : "status");
  a.innerHTML = `${icono(tipo === "error" ? "cerrar" : "ok")}<span>${esc(texto)}</span>`;
  pila.append(a); setTimeout(() => a.classList.add("fuera"), tipo === "error" ? 7000 : 4500); setTimeout(() => a.remove(), tipo === "error" ? 7400 : 4900);
}

/* Cuenta de alertas pendientes en el menú. */
export function actualizarCuentas(resumen) {
  const n = resumen?.ordenar?.alertasPendientes ?? resumen?.totales?.alertas_pendientes ?? 0, b = $("#n-alertas");
  if (b) { b.textContent = n > 99 ? "99+" : n; b.classList.toggle("oculto", !n); b.title = `${n} alertas pendientes de revisar`; }
}

/* Listas de clasificación (central, unidad, sistema), una sola vez por sesión. */
let listas = null;
export async function listasClasificacion() { return listas ??= await api("/api/catalogo/listas"); }

/* Navegación entre áreas: #/area?param=valor */
export function ir(id, params) { location.hash = "#/" + id + (params && [...new URLSearchParams(params)].length ? "?" + new URLSearchParams(params) : ""); }

/* ECharts (servido por TRAZA, sin internet), cargado una sola vez y solo cuando hace falta. */
let echartsListo = null;
export function cargarEcharts() {
  return echartsListo ??= new Promise((ok, mal) => {
    if (window.echarts) return ok(window.echarts);
    const s = document.createElement("script"); s.src = "/graficas/echarts.min.js";
    s.onload = () => ok(window.echarts); s.onerror = () => { echartsListo = null; mal(new Error("No se pudo cargar la biblioteca de gráficas.")); };
    document.head.append(s);
  });
}

/* Estado de verificación (Gestor CT) como pastilla. */
const CAL = { al_dia: ["Al día", "bien"], por_vencer: ["Por vencer", "g-media"], vencido: ["Vencida", "g-critica"], requiere_recal: ["Requiere nueva verificación", "g-critica"], sin_prueba: ["Sin verificar", "g-alta"], no_aplica: ["No aplica", ""] };
export const chipCal = e => e ? `<span class="chip ${(CAL[e] || ["", ""])[1]}">${esc((CAL[e] || [e])[0])}</span>` : "";

/* Lista de cambios de atributos: campo: antes → después. */
export const cambiosHtml = cambios => (cambios || []).map(c =>
  `<div class="cambio"><span class="mono">${esc(c.campo)}</span>: <del>${esc(c.antes ?? "(vacío)")}</del> → <ins>${esc(c.despues ?? "(vacío)")}</ins></div>`).join("");
