/* Gestor CT · Gestor de Verificaciones de Temperatura · página del servidor central.
   Vistas: Inicio (tablero), Tags, Sensores, Pruebas, Calendario y Usuarios (admins), Informe imprimible. */
'use strict';
const SIN_OBS = 'Aprobado sin observaciones.';   // texto por defecto al aprobar una prueba sin comentarios (14-12-2026)
const $ = s => document.querySelector(s);
const esc = v => String(v ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
let YO = null;

/* ---------- Utilidades ---------- */
async function api(ruta, opc = {}) {
  const o = { headers: {}, ...opc };
  if (o.json !== undefined) { o.body = JSON.stringify(o.json); o.headers['Content-Type'] = 'application/json'; o.method ??= 'POST'; delete o.json; }
  const r = await fetch(ruta, o);
  const txt = await r.text(); let d = null;
  try { d = txt ? JSON.parse(txt) : null; } catch { d = null; }
  if (!r.ok) throw new Error(d?.error || txt || `Error ${r.status}`);
  return d;
}
function toast(msg, err = false) {
  const t = $('#toast'); t.textContent = msg; t.className = err ? 'err' : ''; t.hidden = false;
  clearTimeout(toast.h); toast.h = setTimeout(() => t.hidden = true, err ? 7000 : 3500);
}
const fFecha = iso => iso ? new Date(iso).toLocaleString('es-CR', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: false }) : '—';
const fDia = iso => { if (!iso) return '—'; const d = iso.length === 10 ? new Date(iso + 'T12:00:00') : new Date(iso); return d.toLocaleDateString('es-CR', { day: '2-digit', month: '2-digit', year: 'numeric' }); };
const fNum = (v, d = 3) => v == null || !isFinite(v) ? '—' : Number(v).toFixed(d);
const fSig = (v, d = 3) => v == null || !isFinite(v) ? '—' : (v > 0 ? '+' : '') + Number(v).toFixed(d);
const hoyISO = () => { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };
const sumaDias = (iso, n) => { const d = new Date(iso + 'T12:00:00'); d.setDate(d.getDate() + n); return d.toISOString().slice(0, 10); };
const DIAS_RONDA = 2;   // duración habitual de una ronda: el fin se propone 2 días después del inicio

const EST_CAL = { al_dia: 'Al día', por_vencer: 'Por vencer', vencido: 'Vencido', requiere_recal: 'Requiere nueva verificación', sin_prueba: 'Sin prueba', no_aplica: 'No aplica' };
const EST_PR = { recibida: 'Por aprobar', aprobada: 'Aprobada', rechazada: 'Rechazada', simulada: 'Simulada', anulada: 'Anulada' };
const EST_RONDA = { programada: 'Programada', en_curso: 'En curso', atrasada: 'Atrasada', cerrada: 'Cerrada' };
const TIPO = { multipunto: 'Multipunto', punto_unico: 'Punto único', histeresis: 'Histéresis' };
const MOMENTO = { as_found: 'As-found', as_left: 'As-left' };
const RES = { cumple: 'Cumple', no_cumple: 'No cumple', sin_veredicto: 'Sin veredicto' };
const ROL = { owner: 'Owner', admin: 'Administrador', tecnico: 'Técnico', sin_acceso: 'Sin acceso' };
const TIPO_SENSOR = { RTD: 'RTD (termorresistencia)', TERMOPAR: 'Termopar', TRANSMISOR: 'Transmisor con sensor', CARATULA: 'Termómetro de carátula' };
const chip = (clase, txt) => `<span class="chip ${esc(clase)}">${esc(txt)}</span>`;
const chipCal = e => chip(e, EST_CAL[e] || e);
const chipPr = p => chip(p.estado, EST_PR[p.estado] || p.estado) + (p.correccion_pendiente > 0 ? ' ' + chip('recibida', 'Corrección por aprobar') : '') + (p.rev > 0 ? ' ' + chip('info', 'Rev. ' + p.rev) : '');
const chipRes = r => r ? chip(r, RES[r] || r) : '';
const tipoTxt = p => (TIPO[p.tipo] || p.tipo) + (p.momento ? ` · ${MOMENTO[p.momento] || p.momento}` : '');
// Avance de una ronda: verde = aprobadas; ámbar claro = realizadas que esperan la revisión del ingeniero (mismo criterio que la Estación).
const avance = r => {
  const t = r.tags_total || 0, a = r.tags_aprobados || 0, h = Math.max(a, r.tags_probados || 0), p = x => t > 0 ? 100 * x / t : 0;
  return `<div class="fila" title="${h} de ${t} realizadas · ${a} aprobadas"><div class="barra-avance" style="flex:1"><i style="width:${p(a)}%"></i><i class="realizada" style="width:${p(h - a)}%"></i></div>
    <span class="sub">${h}/${t}${h ? ` · ${a} aprob.` : ''}</span></div>`;
};
/* Estado de un tag en una ronda: manda su prueba más reciente de la ronda (simuladas solo con el modo práctica). */
const EST_TAG_RONDA = { aprobada: ['al_dia', 'Aprobada'], por_aprobar: ['recibida', 'Realizada · por aprobar'], rechazada: ['rechazada', 'Rechazada · repetir'] };
function estadosRonda(pruebas, ronda) {
  const m = new Map();
  for (const p of pruebas) {
    if (p.ronda_id !== ronda.id || !p.tid || (p.simulada && !YO.aprobar_simuladas)) continue;
    const a = m.get(p.tid); if (a && a.inicio >= p.inicio) continue;
    m.set(p.tid, { inicio: p.inicio, estado: p.estado === 'aprobada' ? 'aprobada' : p.estado === 'rechazada' ? 'rechazada' : 'por_aprobar' });
  }
  return new Map([...m].map(([k, v]) => [k, v.estado]));
}

// Tolerancia IEC 60751 (°C) según la clase.
const TOL = { AA: [0.10, 0.0017], A: [0.15, 0.002], B: [0.30, 0.005], C: [0.60, 0.01], 'Estándar': [1.0, 0.015] };   // Estándar: clase interna de Coopelesca
const tolerancia = (clase, t) => TOL[clase] ? TOL[clase][0] + TOL[clase][1] * Math.abs(t) : null;

/* ---------- Diálogo genérico ---------- */
function dialogo(titulo, cuerpo, { ok = 'Guardar', alGuardar, ancho } = {}) {
  const dlg = $('#dlg'), f = $('#dlgForm');
  dlg.style.width = ancho || '';
  f.innerHTML = `<h2 style="margin-bottom:12px">${esc(titulo)}</h2>${cuerpo}<div class="msg-error" id="dlgErr"></div>
    <div class="acciones"><button value="cancelar" formnovalidate>Cancelar</button>${ok ? `<button class="primario" value="ok">${esc(ok)}</button>` : ''}</div>`;
  f.onsubmit = async ev => {
    if (ev.submitter?.value !== 'ok') return;
    ev.preventDefault();
    try { const r = await alGuardar?.(new FormData(f), f); if (r !== false) dlg.close(); }
    catch (e) { $('#dlgErr').textContent = e.message; }
  };
  dlg.showModal();
  return f;
}
const fdObj = fd => Object.fromEntries([...fd.entries()].map(([k, v]) => [k, typeof v === 'string' ? v.trim() : v]));
const numO = v => v === '' || v == null ? null : Number(String(v).replace(',', '.'));

/* ---------- Enrutador ---------- */
const RUTAS = { '': inicio, tags, tag, sensores, sensor, pruebas, prueba, corregir, calendario, usuarios, informe, equipo, calpozo, rondas, ronda, archivo };
async function navegar() {
  const [ruta, qs] = (location.hash.replace(/^#\/?/, '') || '').split('?');
  const [nombre, ...resto] = ruta.split('/');
  const params = Object.fromEntries(new URLSearchParams(qs || ''));
  document.querySelectorAll('#menu a').forEach(a => a.setAttribute('aria-current', a.getAttribute('href') === '#/' + nombre ? 'page' : 'false'));
  const v = $('#vista');
  const fn = RUTAS[nombre];
  if (!fn) { v.innerHTML = '<div class="vacio">Página no encontrada.</div>'; return; }
  apilar(); tituloVista = '';
  try { await fn(v, resto.map(decodeURIComponent), params); }
  catch (e) { v.innerHTML = `<div class="aviso err">${esc(e.message)}</div>`; }
  pila[pila.length - 1].titulo = tituloVista || TITULOS[nombre] || 'Inicio';
  window.scrollTo(0, 0);
}
window.addEventListener('hashchange', navegar);
/* Esc = volver: hace lo mismo que el botón «← …» de la pantalla (o «‹ Volver» en los informes). Si hay un diálogo abierto,
   Esc solo lo cierra (lo hace el navegador). En la pestaña Pruebas, Esc cierra la última ronda o el último año abierto. */
document.addEventListener('keydown', e => {
  if (e.key !== 'Escape' || e.defaultPrevented || e.isComposing || document.querySelector('dialog[open]')) return;
  if (e.target.matches?.('textarea, input:not([type=checkbox]):not([type=radio])')) { e.target.blur(); return; }   // en un campo de texto, Esc solo sale del campo
  const b = document.querySelector('.migas .volver') || document.querySelector('.cabecera a[href^="javascript:history.back"]');
  if (b) { e.preventDefault(); b.click(); return; }
  const abierta = [...document.querySelectorAll('tr.grupo')].reverse().find(tr => !tr.hidden && tr.nextElementSibling && !tr.nextElementSibling.hidden)
    || [...document.querySelectorAll('tr.anio')].reverse().find(tr => tr.querySelector('.flecha-grupo')?.textContent === '▾');
  if (abierta) { e.preventDefault(); abierta.click(); }
});
/* Botón para volver: muestra el nombre de la pantalla de la que se vino ("← Tags · CHAZ", "← Sensores"…) y regresa a ella
   con sus filtros. Si la ficha se abrió desde un enlace directo, lleva a la lista correspondiente. */
const TITULOS = { '': 'Inicio', tags: 'Tags', sensores: 'Sensores', pruebas: 'Pruebas', calendario: 'Calendario', usuarios: 'Usuarios', informe: 'Informe', equipo: 'Equipo', rondas: 'Rondas', archivo: 'Pruebas' };
const pila = [];
let tituloVista = '';
function apilar() {
  const h = location.hash || '#/';
  if (pila.length >= 2 && pila[pila.length - 2].hash === h) pila.pop();            // se volvió atrás
  else if (pila[pila.length - 1]?.hash !== h) pila.push({ hash: h, titulo: '' });  // pantalla nueva
}
function volverAtras(destino) { if (pila.length >= 2) history.back(); else location.hash = destino; }
const migas = (destino, etiqueta) => {
  const prev = pila[pila.length - 2];
  return `<div class="migas"><button type="button" class="volver" onclick="volverAtras('${esc(destino)}')" title="Volver">← ${esc(prev ? prev.titulo : etiqueta)}</button></div>`;
};

/* ================= Inicio / tablero ================= */
async function inicio(v) {
  const [d, todas] = await Promise.all([api('api/tablero'), YO.admin ? api('api/rondas?cerradas=true').catch(() => []) : Promise.resolve([])]);
  const t = d.totales;
  // Rondas (02-12-2026): acceso directo al informe general de cada ronda desde Inicio. Se muestran las rondas abiertas
  // (programadas, en curso, atrasadas) y la última cerrada de cada central; el resto está en Pruebas.
  const abierta = r => r.estado !== 'cerrada';
  const ultimaDe = {}; for (const r of [...todas].sort((a, b) => b.inicio.localeCompare(a.inicio))) if (!ultimaDe[r.central]) ultimaDe[r.central] = r;
  const ultCerrada = {}; for (const r of [...todas].filter(x => !abierta(x)).sort((a, b) => b.inicio.localeCompare(a.inicio))) if (!ultCerrada[r.central]) ultCerrada[r.central] = r;
  const ORD = { atrasada: 0, en_curso: 1, programada: 2, cerrada: 3 };
  const rondasInicio = [...todas.filter(abierta), ...Object.values(ultCerrada)]
    .sort((a, b) => (ORD[a.estado] ?? 9) - (ORD[b.estado] ?? 9) || b.inicio.localeCompare(a.inicio) || a.central.localeCompare(b.central));
  const pendRonda = r => (r.n_por_aprobar ? ' ' + chip('recibida', `${r.n_por_aprobar} prueba${r.n_por_aprobar === 1 ? '' : 's'} por aprobar`) : '')
    + (r.n_corr_por_aprobar ? ' ' + chip('recibida', `${r.n_corr_por_aprobar} correcci${r.n_corr_por_aprobar === 1 ? 'ón' : 'ones'} por aprobar`) : '');
  const tarjetaRonda = r => `<div class="tarjeta ronda-ini">
      <div class="fila"><b style="margin-right:auto;font-size:15px">${esc(r.nombre)}</b>${chip(r.estado, EST_RONDA[r.estado])}</div>
      <div class="sub">${esc(r.central)} · ${fDia(r.inicio)} – ${fDia(r.fin)} · ${r.tipo === 'puntual' ? `Puntual · ${r.tags.length} tags` : 'Completa'}</div>
      <div style="margin:8px 0">${avanceAprobado(r)}</div>
      <div class="sub">${r.n_aprobadas} prueba${r.n_aprobadas === 1 ? '' : 's'} aprobada${r.n_aprobadas === 1 ? '' : 's'}${pendRonda(r)}</div>
      <div class="ronda-ini-acc"><a class="btn-informe" href="#/ronda/${r.id}" title="Informe general de la ronda (PDF, correo, SharePoint)"><span aria-hidden="true">📄</span> Informe general</a>
        <a href="#/pruebas?ronda_id=${r.id}">Pruebas</a><a href="#/tags?central=${esc(r.central)}&ronda=${r.id}">Tags</a></div></div>`;
  const filas = d.centrales.map(c => {
    // Ronda de la central: la abierta si hay; si no, la última (cerrada). Clic → su informe general.
    const r = (YO.admin ? (todas.find(x => x.central === c.central && abierta(x)) || ultimaDe[c.central]) : null) || c.ronda;
    return `<tr class="clic" data-ir="#/tags?central=${esc(c.central)}">
      <td><b>${esc(c.central)}</b></td><td class="num">${c.total}</td><td class="num">${c.con_sensor}</td>
      <td class="num">${c.al_dia}</td><td class="num">${c.por_vencer || ''}</td><td class="num">${c.vencido || ''}</td>
      <td class="num">${c.requiere_recal ? `<a href="#/tags?central=${esc(c.central)}&estado=requiere_recal" onclick="event.stopPropagation()" class="num-err">${c.requiere_recal}</a>` : ''}</td><td class="num">${c.sin_prueba}</td>
      ${YO.admin ? `<td class="num">${c.pendientes_aprobacion || ''}</td>` : ''}
      <td>${r ? `${YO.admin ? `<a href="#/ronda/${r.id}" onclick="event.stopPropagation()" title="Informe general de la ronda"><b>${esc(r.nombre)}</b></a>` : esc(r.nombre)} ${chip(r.estado, EST_RONDA[r.estado])}<div class="sub">${fDia(r.inicio)} – ${fDia(r.fin)}</div>` : '<span class="tenue">—</span>'}</td>
      <td style="min-width:140px">${r ? (YO.admin ? avanceAprobado(r) : avance(r)) : ''}</td>
      <td>${fDia(c.proximo_vencimiento)}</td></tr>`;
  }).join('');
  const corr = YO.admin ? await api('api/correcciones?pendientes=true').catch(() => []) : [];
  const porAprobar = YO.admin ? `<section class="tarjeta"><h3>Pruebas por aprobar (${d.por_aprobar.length})</h3>${tablaPruebas(d.por_aprobar, true)}</section>` : '';
  const corrAprobar = corr.length ? `<section class="tarjeta"><h3>Correcciones por aprobar (${corr.length})</h3><div class="tabla-env"><table>
      <thead><tr><th>Prueba</th><th>Cambios</th><th>Motivo</th><th>Solicitada</th></tr></thead><tbody>
      ${corr.map(k => `<tr class="clic" data-ir="#/prueba/${k.prueba_id}"><td><b>${esc(k.tag_nombre || 'Prueba libre')}</b><div class="sub">${fFecha(k.prueba_inicio)}</div></td>
        <td>${cambiosTxt(k.cambios_json)}</td><td>${esc(k.motivo)}</td><td>${esc(k.solicitante_nombre || k.solicitante)}<div class="sub">${fFecha(k.solicitada)}</div></td></tr>`).join('')}
      </tbody></table></div></section>` : '';
  const misRondas = d.mis_rondas.length ? d.mis_rondas.map(r => `<div class="tarjeta">
      <div class="fila"><b style="margin-right:auto">${esc(r.nombre)}</b>${r.tipo === 'puntual' ? chip('info', `Puntual · ${r.tags.length} tags`) + ' ' : ''}${chip(r.estado, EST_RONDA[r.estado])}</div>
      <div class="sub">${esc(r.central)} · ${fDia(r.inicio)} – ${fDia(r.fin)}</div>
      <div style="margin:8px 0">${avance(r)}</div>
      <a href="#/tags?central=${esc(r.central)}&ronda=${r.id}">Ver tags hechos y pendientes →</a></div>`).join('') : '<div class="vacio">No hay rondas abiertas.</div>';
  v.innerHTML = `
    <div class="cabecera"><h2>${YO.admin ? 'Tablero de verificaciones' : 'Mi trabajo'}</h2><span class="sub">Intervalo: ${YO.intervalo_dias} días · aviso ${YO.aviso_dias} días antes</span></div>
    <div class="kpis">
      <div class="kpi info"><b>${t.total}</b><span>Tags a verificar</span></div>
      <div class="kpi ok"><b>${t.al_dia}</b><span>Al día</span></div>
      <div class="kpi warn"><b>${t.por_vencer}</b><span>Por vencer</span></div>
      <div class="kpi err"><b>${t.vencido}</b><span>Vencidos</span></div>
      <a class="kpi err" href="#/tags?estado=requiere_recal" title="Su última prueba aprobada NO cumple: hay que volver a verificar o cambiar el sensor"><b>${t.requiere_recal || 0}</b><span>Requieren nueva verificación</span></a>
      <div class="kpi"><b>${t.sin_prueba}</b><span>Sin prueba aprobada</span></div>
      ${YO.admin ? `<div class="kpi warn"><b>${t.pendientes_aprobacion}</b><span>Por aprobar</span></div>` : ''}
    </div>
    ${avisoPozos(d.pozos)}
    ${YO.admin
      ? `<section><div class="cabecera-tarjeta"><h3>Rondas</h3><a href="#/rondas" class="sub">Ver todas las rondas →</a></div>
          <div class="rejilla">${rondasInicio.map(tarjetaRonda).join('') || '<div class="vacio">Todavía no hay rondas. Se crean en el Calendario.</div>'}</div></section>`
      : `<section><h3>Rondas abiertas</h3><div class="rejilla">${misRondas}</div></section>`}
    ${corrAprobar}
    ${porAprobar}
    <section class="tarjeta"><h3>Por central</h3><div class="tabla-env"><table>
      <thead><tr><th>Central</th><th class="num">Tags</th><th class="num">Con sensor</th><th class="num">Al día</th><th class="num">Por vencer</th><th class="num">Vencidos</th><th class="num" title="Última prueba aprobada no cumple">Volver a verificar</th>
      <th class="num">Sin prueba</th>${YO.admin ? '<th class="num">Por aprobar</th>' : ''}<th>${YO.admin ? 'Ronda (clic: informe general)' : 'Ronda'}</th><th>Avance</th><th>Próx. vencimiento</th></tr></thead>
      <tbody>${filas || '<tr><td colspan="12" class="vacio">Sin tags. ¿Ya se sincronizó con el Gestor de Tags?</td></tr>'}</tbody></table></div></section>
    ${d.mis_pruebas.length ? `<section class="tarjeta"><h3>Mis pruebas recientes</h3>${tablaPruebas(d.mis_pruebas)}</section>` : ''}`;
  clicFilas(v);
}
function clicFilas(v) { v.querySelectorAll('tr[data-ir]').forEach(tr => tr.onclick = () => { recordarListaPruebas(tr); location.hash = tr.dataset.ir; }); }
/* ← → en el informe de una prueba: recorre las pruebas de la tabla desde la que se abrió, en su orden. Si se abrió por
   un enlace directo, recorre las de su ronda. */
function recordarListaPruebas(tr) {
  if (!tr.dataset.ir.startsWith('#/prueba/')) return;
  const ids = [...new Set([...tr.closest('table').querySelectorAll('tr[data-ir^="#/prueba/"]')].map(x => x.dataset.ir.slice(9)))];
  sessionStorage.setItem('ct.listaPruebas', JSON.stringify(ids));
}
async function vecinosPrueba(p) {
  let ids = jsonSeguro(sessionStorage.getItem('ct.listaPruebas')) || [];
  if (!ids.includes(p.id) && p.ronda_id) {
    ids = (await api(`api/pruebas?ronda_id=${p.ronda_id}&simuladas=true&limite=2000`).catch(() => [])).map(x => x.id);
    sessionStorage.setItem('ct.listaPruebas', JSON.stringify(ids));
  }
  const i = ids.indexOf(p.id);
  return i < 0 || ids.length < 2 ? null : { i, n: ids.length, ant: ids[i - 1], sig: ids[i + 1] };
}
// Cambia de prueba sin agregar un paso al historial: «← Pruebas» y Esc siguen volviendo a la lista.
function irAPrueba(pid) { if (!pid) return; pila.pop(); location.replace('#/prueba/' + pid); }
document.addEventListener('keydown', e => {
  if ((e.key !== 'ArrowLeft' && e.key !== 'ArrowRight') || e.defaultPrevented || e.altKey || e.ctrlKey || e.metaKey || e.shiftKey) return;
  if (document.querySelector('dialog[open]') || e.target.matches?.('textarea, input, select, [contenteditable]')) return;   // visor de fotos, campos de texto
  const b = document.getElementById(e.key === 'ArrowLeft' ? 'btnPruebaAnt' : 'btnPruebaSig');
  if (b && !b.disabled) { e.preventDefault(); b.click(); }
});

function tablaPruebas(lista, conCentral = true) {
  if (!lista?.length) return '<div class="vacio">Sin pruebas.</div>';
  return `<div class="tabla-env"><table><thead><tr><th>Fecha</th>${conCentral ? '<th>Central</th>' : ''}<th>Tag</th><th>Tipo</th><th>Sensor</th><th>Técnico</th><th>Resultado</th><th>Estado</th></tr></thead><tbody>
    ${lista.map(p => `<tr class="clic" data-ir="#/prueba/${p.id}"><td>${fFecha(p.inicio)}</td>${conCentral ? `<td>${esc(p.central || '—')}</td>` : ''}
      <td>${p.tid ? `<span class="mono">${esc(p.tag_nombre)}</span>` : '<i class="tenue">Prueba libre</i>'}${p.previa_instalacion ? ' <span class="chip info" title="El sensor se instaló en el tag después de esta prueba">previa a la instalación</span>' : ''}${p.fuera_ronda ? ` <span class="chip por_vencer" title="${esc(p.motivo_fuera_ronda || '')}">Fuera de ronda</span>` : ''}</td>
      <td>${esc(tipoTxt(p))}</td><td>${esc(p.sensor_modelo || '')}<div class="sub mono">${esc(p.sensor_serie || '')}</div></td>
      <td>${esc(p.tecnico_nombre || p.tecnico)}</td><td>${chipRes(p.resultado)}</td><td>${chipPr(p)}</td></tr>`).join('')}</tbody></table></div>`;
}

/* ================= Tags ================= */
// Próxima prueba de un tag: inicio de la próxima ronda abierta de su central. Si ya se probó en la ronda en curso, la siguiente.
const diaLocal = iso => { const d = new Date(iso); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };
/* ¿El tag está en la ronda? Mismo criterio que TRAZA (RondaPedido.SqlTagEnRonda, 15-12-2026): agregado a mano o de la ronda puntual = sí;
   ronda completa = si es de sus unidades y no se quitó a mano. */
const tagEnRonda = (r, t) => (r.tags || []).includes(t.tid) || (r.tipo !== 'puntual' && !(r.excluidos || []).includes(t.tid)
  && (!r.unidad_gen || String(r.unidad_gen).split(',').includes(t.unidad_gen)));function proximaPrueba(t, rondas) {
  if (t.estado_cal === 'no_aplica') return null;
  const hoy = hoyISO(), ultima = t.ultima_prueba ? diaLocal(t.ultima_prueba) : null;
  return rondas.filter(r => r.central === t.central && tagEnRonda(r, t) && r.estado !== 'cerrada' && r.fin >= hoy && !(ultima && ultima >= r.inicio && ultima <= r.fin))
    .sort((a, b) => a.inicio.localeCompare(b.inicio))[0] || null;
}
function textoProxima(t, rondas) {
  if (t.estado_cal === 'no_aplica') return '';
  const r = proximaPrueba(t, rondas);
  if (r) return `<div class="sub" title="${esc(r.nombre)}">Próxima prueba: <b>${fDia(r.inicio)}</b></div>`;
  return `<div class="sub">${t.vence ? `Probar antes del ${fDia(t.vence)}` : 'Sin ronda programada'}</div>`;
}
async function tags(v, _, prm) {
  const [centrales, lista, rondas] = await Promise.all([
    api('api/centrales'),
    api('api/tags?' + new URLSearchParams({ central: prm.central || '', q: prm.q || '', estado: prm.estado || '' })),
    api('api/rondas?cerradas=true')]);
  const ronda = prm.ronda ? rondas.find(r => String(r.id) === prm.ronda) : null;
  tituloVista = prm.central ? `Tags · ${prm.central}` : 'Tags';
  let estRonda = null;
  if (ronda) estRonda = estadosRonda(await api('api/pruebas?' + new URLSearchParams({ central: ronda.central, simuladas: 'true', limite: 2000 })), ronda);
  const realizado = t => ['aprobada', 'por_aprobar'].includes(estRonda?.get(t.tid));
  // Solo cuentan los tags de la ronda (puntual: los elegidos; completa: los de sus unidades, más agregados y menos quitados a mano).
  const enRonda = t => !ronda || tagEnRonda(ronda, t);
  const filas = lista.map(t => `<tr class="clic" data-ir="#/tag/${t.tid}">
      <td class="mono">${esc(t.tid)}</td><td><span class="mono">${esc(t.tag)}</span><div class="sub">${esc(t.descripcion || '')}</div></td>
      ${prm.central ? '' : `<td>${esc(t.central)}</td>`}
      <td>${t.sensor_id ? `${esc(t.sensor_modelo)}<div class="sub mono">${esc(t.sensor_serie)}</div>` : '<span class="tenue">Sin sensor registrado</span>'}</td>
      <td>${fDia(t.ultima_aprobada)}</td><td>${t.vence ? `${fDia(t.vence)}<div class="sub">${t.dias_para_vencer < 0 ? `hace ${-t.dias_para_vencer} días` : `en ${t.dias_para_vencer} días`}</div>` : '—'}</td>
      <td>${chipCal(t.estado_cal)}${t.pendientes ? ` ${chip('recibida', t.pendientes + ' por aprobar')}` : ''}${textoProxima(t, rondas)}</td>
      ${estRonda ? `<td>${t.estado_cal === 'no_aplica' || !enRonda(t) ? '' : estRonda.has(t.tid) ? chip(...EST_TAG_RONDA[estRonda.get(t.tid)]) : chip('sin_prueba', 'Pendiente')}</td>` : ''}</tr>`).join('');
  const hechos = estRonda ? lista.filter(t => t.estado_cal !== 'no_aplica' && enRonda(t) && realizado(t)).length : 0;
  const aprobados = estRonda ? lista.filter(t => t.estado_cal !== 'no_aplica' && estRonda.get(t.tid) === 'aprobada').length : 0;
  const aplican = lista.filter(t => t.estado_cal !== 'no_aplica' && enRonda(t)).length;
  v.innerHTML = `
    <div class="cabecera"><h2>Tags de temperatura${prm.central ? ' · ' + esc(prm.central) : ''}</h2>
      ${YO.admin ? '<button id="btnSincro">Sincronizar con el Gestor de Tags</button>' : ''}</div>
    ${ronda ? `<div class="aviso info">Ronda <b>${esc(ronda.nombre)}</b> (${fDia(ronda.inicio)} – ${fDia(ronda.fin)}): <b>${hechos}</b> de ${aplican} tags realizados · <b>${aprobados}</b> aprobados.</div>` : ''}
    <form class="filtros tarjeta" id="fTags">
      <label>Central<select name="central"><option value="">Todas</option>${centrales.map(c => `<option ${c.central === prm.central ? 'selected' : ''}>${esc(c.central)}</option>`).join('')}</select></label>
      <label>Estado<select name="estado"><option value="">Todos</option>${Object.entries(EST_CAL).map(([k, t]) => `<option value="${k}" ${k === prm.estado ? 'selected' : ''}>${t}</option>`).join('')}</select></label>
      <label style="flex:1;min-width:200px">Buscar<input name="q" value="${esc(prm.q || '')}" placeholder="Tag, descripción, ID o serie del sensor"></label>
      ${prm.ronda ? `<input type="hidden" name="ronda" value="${esc(prm.ronda)}">` : ''}
      <button class="primario">Filtrar</button><span class="sub">${lista.length} tags</span>
    </form>
    <section class="tarjeta tabla-env"><table><thead><tr><th>ID</th><th>Tag</th>${prm.central ? '' : '<th>Central</th>'}<th>Sensor instalado</th><th>Última aprobada</th><th>Vence</th><th>Estado</th>${estRonda ? '<th>Ronda</th>' : ''}</tr></thead>
    <tbody>${filas || '<tr><td colspan="8" class="vacio">Sin resultados.</td></tr>'}</tbody></table></section>`;
  $('#fTags').onsubmit = e => { e.preventDefault(); location.hash = '#/tags?' + new URLSearchParams([...new FormData(e.target)].filter(([, x]) => x)); };
  $('#fTags [name=central]').onchange = $('#fTags [name=estado]').onchange = () => $('#fTags').requestSubmit();
  const bs = $('#btnSincro');
  if (bs) bs.onclick = async () => { bs.disabled = true; try { const r = await api('api/tags/sincronizar', { method: 'POST' }); toast(r.mensaje, !r.ok); navegar(); } catch (e) { toast(e.message, true); } finally { bs.disabled = false; } };
  clicFilas(v);
}

/* Pruebas no enviadas (descartadas en la Estación, detenidas o interrumpidas): el ingeniero ve también lo que no llegó como prueba. */
const ORIGEN_DESC = { tecnico: 'Descartada por el técnico', detenida: 'Detenida', interrumpida: 'Interrumpida' };
function tablaDescartes(ds, conTag = false) {
  if (!ds?.length) return '<div class="vacio">Sin pruebas descartadas.</div>';
  return `<div class="tabla-env"><table><thead><tr><th>Fecha</th>${conTag ? '<th>Tag</th>' : ''}<th>Tipo</th><th>Sensor</th><th>Técnico</th><th>Resultado</th><th class="num">Error máx.</th><th>Motivo</th></tr></thead><tbody>
    ${ds.map(x => `<tr><td>${fFecha(x.inicio)}</td>${conTag ? `<td class="mono">${esc(x.tag_nombre || 'Prueba libre')}</td>` : ''}
      <td>${esc(TIPO[x.tipo] || x.tipo || '')}${x.simulada ? ' ' + chip('simulada', 'Simulada') : ''}</td><td class="mono">${esc(x.sensor_serie || '')}</td>
      <td>${esc(x.tecnico_nombre || x.tecnico)}</td><td>${x.resultado ? chipRes(x.resultado) : ''}</td><td class="num">${x.error_max != null ? '±' + fNum(x.error_max, 3) + ' °C' : '—'}</td>
      <td>${chip(x.origen === 'tecnico' ? 'por_vencer' : 'sin_prueba', ORIGEN_DESC[x.origen] || x.origen)}<div class="sub">${esc(x.motivo)}</div></td></tr>`).join('')}</tbody></table></div>`;
}
async function tag(v, [tid]) {
  const [d, rondas, desc] = await Promise.all([api('api/tags/' + encodeURIComponent(tid)), api('api/rondas'), api('api/descartes?tid=' + encodeURIComponent(tid)).catch(() => [])]);
  const t = d.tag; tituloVista = t.tag;
  const actual = d.instalaciones.find(i => !i.hasta);
  const prox = proximaPrueba(t, rondas);
  v.innerHTML = `
    ${migas(`#/tags?central=${encodeURIComponent(t.central)}`, `Tags · ${t.central}`)}
    <div class="cabecera"><h2 class="mono">${esc(t.tag)}</h2>${chipCal(t.estado_cal)}
      ${YO.admin ? `<button id="btnAlcance">${t.aplica ? 'Marcar como “no se verifica”' : 'Volver a incluir'}</button>` : ''}</div>
    <div class="rejilla">
      <section class="tarjeta"><h3>Tag</h3><dl class="kv">
        <dt>ID</dt><dd class="mono">${esc(t.tid)}</dd><dt>Central</dt><dd>${esc(t.central)}</dd>
        <dt>Descripción</dt><dd>${esc(t.descripcion || '—')}</dd><dt>Nombre propuesto</dt><dd class="mono">${esc(t.nombre_propuesto || '—')}</dd>
        <dt>Rango (Historian)</dt><dd>${fNum(t.min_eu, 0)} a ${fNum(t.max_eu, 0)} ${esc(t.unidad || '')}</dd>
        <dt>Última aprobada</dt><dd>${fDia(t.ultima_aprobada)}</dd><dt>Vence</dt><dd>${fDia(t.vence)}${t.dias_para_vencer != null ? ` (${t.dias_para_vencer < 0 ? 'hace ' + -t.dias_para_vencer : 'en ' + t.dias_para_vencer} días)` : ''}</dd>
        ${t.aplica ? `<dt>Próxima prueba</dt><dd>${prox ? `<b>${fDia(prox.inicio)}</b> · ronda ${esc(prox.nombre)} (${fDia(prox.inicio)} – ${fDia(prox.fin)})` : t.vence ? `Sin ronda programada · probar antes del ${fDia(t.vence)}` : 'Sin ronda programada'}</dd>`
          : `<dt>No se verifica</dt><dd>${esc(t.motivo_no_aplica)}</dd>`}
      </dl></section>
      <section class="tarjeta"><h3>Sensor instalado</h3>${actual ? `<dl class="kv">
          <dt>Sensor</dt><dd><a href="#/sensor/${actual.sensor_id}">${esc(nombreSensor(actual))}</a></dd>
          <dt>Serie</dt><dd class="mono">${serieTxt(actual)}</dd><dt>Tipo</dt><dd>${esc(TIPO_SENSOR[actual.tipo] || actual.tipo)} ${esc(actual.elemento || '')} ${actual.clase ? '· clase ' + esc(actual.clase) : ''}</dd>
          <dt>Desde</dt><dd>${fFecha(actual.desde)} · ${esc(actual.por_nombre || actual.por)}</dd></dl>`
        : '<div class="aviso warn">Este tag todavía no tiene un sensor registrado. Se registra desde la Estación, antes de la primera prueba.</div>'}
        ${YO.tecnico ? `<div class="acciones"><button id="btnInstalar">${actual ? 'Cambiar sensor' : 'Registrar sensor'}</button>${actual ? '<button id="btnRetirar" class="peligro">Retirar sensor</button>' : ''}</div>` : ''}
      </section>
    </div>
    ${d.pruebas.length ? `<section class="tarjeta"><div class="cabecera-tarjeta"><h3>Última prueba</h3><button onclick="location.hash='#/prueba/${d.pruebas[0].id}'">Ver informe</button></div>
      <div id="ultimaPrueba"><div class="vacio">Cargando gráficas…</div></div></section>` : ''}
    <section class="tarjeta"><h3>Historial de pruebas</h3>${tablaPruebas(d.pruebas, false)}</section>
    ${desc.length ? `<section class="tarjeta"><h3>Pruebas no enviadas (${desc.length})</h3>
      <div class="sub" style="margin-bottom:6px">Pruebas que el técnico hizo en la Estación y no envió: descartadas con su motivo, detenidas o interrumpidas.</div>${tablaDescartes(desc)}</section>` : ''}
    <section class="tarjeta"><h3>Historial de sensores en este tag</h3>${d.instalaciones.length ? `<div class="tabla-env"><table>
      <thead><tr><th>Desde</th><th>Hasta</th><th>Sensor</th><th>Serie</th><th>Motivo</th><th>Registró</th></tr></thead><tbody>
      ${d.instalaciones.map(i => `<tr class="clic" data-ir="#/sensor/${i.sensor_id}"><td>${fFecha(i.desde)}</td><td>${i.hasta ? fFecha(i.hasta) : chip('al_dia', 'Instalado')}</td>
        <td>${esc(nombreSensor(i))}</td><td class="mono">${serieTxt(i)}</td><td>${esc(i.motivo || '')}${i.motivo_retiro ? `<div class="sub">Retiro: ${esc(i.motivo_retiro)}</div>` : ''}</td><td>${esc(i.por_nombre || i.por)}</td></tr>`).join('')}
      </tbody></table></div>` : '<div class="vacio">Sin registros.</div>'}</section>`;
  clicFilas(v);
  // Gráficas de la última prueba (la más reciente, cualquiera sea su estado), con el mismo dibujo del informe.
  if (d.pruebas.length) api('api/pruebas/' + d.pruebas[0].id + '?muestras=true')
    .then(u => { const c = $('#ultimaPrueba'); if (c) c.innerHTML = GestorCTInforme.compacto(paqueteServidor(u), extraServidor(u.prueba)); })
    .catch(e => { const c = $('#ultimaPrueba'); if (c) c.innerHTML = `<div class="vacio">No se pudo cargar la prueba: ${esc(e.message)}</div>`; });
  const ba = $('#btnAlcance');
  if (ba) ba.onclick = () => t.aplica
    ? dialogo('Este tag no se verifica', `<p class="sub">Queda fuera del conteo de la ronda y del tablero. Ejemplo: RTD de estator embebido, no extraíble.</p>
        <label class="obligatorio">Motivo<input name="motivo" required minlength="3" maxlength="200"></label>`,
        { alGuardar: async fd => { await api(`api/tags/${tid}/alcance`, { method: 'PUT', json: { aplica: false, motivo: fd.get('motivo') } }); navegar(); } })
    : api(`api/tags/${tid}/alcance`, { method: 'PUT', json: { aplica: true } }).then(navegar).catch(e => toast(e.message, true));
  const bi = $('#btnInstalar'); if (bi) bi.onclick = () => elegirSensor(t);
  const br = $('#btnRetirar');
  if (br) br.onclick = () => dialogo('Retirar el sensor del tag', `<p class="sub">El sensor ${esc(nombreSensor(actual))} (${actual.serie ? 'serie ' + esc(actual.serie) : 'sin serie'}) queda libre (sin tag). Su historial se conserva.</p>
      <label class="obligatorio">Motivo<input name="motivo" required minlength="3" maxlength="200" placeholder="Dañado, enviado a reparación…"></label>`,
    { ok: 'Retirar', alGuardar: async fd => { await api(`api/instalaciones/${actual.id}/retirar`, { json: { motivo: fd.get('motivo') } }); navegar(); } });
}

async function elegirSensor(t) {
  const libres = await api('api/sensores?libres=true');
  dialogo(`Sensor para ${t.tag}`, `
    <p class="sub">Elija un sensor ya registrado que esté libre, o registre uno nuevo con sus datos físicos.</p>
    <label>Sensor libre<select name="sensor"><option value="">— Registrar uno nuevo —</option>
      ${libres.map(s => `<option value="${s.id}">${esc(nombreSensor(s))} · ${esc(s.serie || 'sin serie')} (n.º ${s.id})</option>`).join('')}</select></label>
    <label>Motivo del cambio<input name="motivo" maxlength="200" placeholder="Alta inicial, reemplazo por falla…"></label>`, {
    ok: 'Continuar', alGuardar: async fd => {
      const sid = fd.get('sensor'), motivo = fd.get('motivo');
      if (sid) { await api('api/instalaciones', { json: { tid: t.tid, sensor_id: Number(sid), motivo } }); toast('Sensor instalado.'); navegar(); return; }
      $('#dlg').close();
      formSensor(null, async s => { await api('api/instalaciones', { json: { tid: t.tid, sensor_id: s.id, motivo } }); toast('Sensor registrado e instalado.'); navegar(); });
      return false;
    }
  });
}

/* ================= Sensores ================= */
// Sugerencias de los campos de texto (se puede escribir otro valor). Dimensiones en pulgadas desde el 28-11-2026.
const SUGERENCIAS = {
  mm: ['NA', '3', '4.5', '6', '6.35', '8', '9.5', '10', '12.7'],
  pulg: ['NA', '1/8', '1/4', '3/8', '1/2', '3/4', '1', '1 1/2', '2', '3', '4', '6', '8', '10', '12', '18', '24'],
  mat: ['Acero inoxidable 316', 'Acero inoxidable 304', 'Inconel 600', 'Latón', 'NA'],
  cab: ['Cabezal DIN B (aluminio)', 'Cabezal DIN A', 'Cabezal miniatura (MA)', 'Sin cabezal: cable de 3 conductores', 'Sin cabezal: cable de 4 conductores', 'Conector', 'NA']
};
const conPulg = v => v == null || v === '' ? '' : /^na$/i.test(String(v)) ? 'NA' : `${v} pulg`;
// Marca, modelo y serie son OPCIONALES desde el 30-11-2026 (en planta casi nunca se encuentran): el seguimiento es por tag.
const nombreSensor = s => [s?.fabricante, s?.modelo].filter(Boolean).join(' ') || (s?.elemento ? `${s.elemento} sin marca ni modelo` : 'Sensor sin marca ni modelo');
const serieTxt = s => s?.serie ? esc(s.serie) : '<span class="tenue">sin serie</span>';
const CAMPOS_SENSOR = [
  ['Identificación', [['tipo', 'Tipo', 'sel', true], ['elemento', 'Elemento (Pt100, K…)'], ['fabricante', 'Fabricante (si se conoce)'], ['modelo', 'Modelo (si se conoce)'], ['serie', 'N.º de serie (si el sensor la trae)']]],
  ['Eléctrico (RTD)', [['r0', 'R0 (Ω)', 'r0', true], ['hilos', 'Hilos', 'hilos', true], ['clase', 'Clase IEC 60751', 'clase', true], ['r_cable_ohm', 'R de cable (Ω)', 'n'], ['cable_m', 'Largo del cable (m)', 'n']]],
  ['Dimensiones', [['diametro_vaina_mm', 'Diámetro de vaina (mm)', 'mm'], ['longitud_pulg', 'Longitud total (pulg)', 'pulg'], ['insercion_pulg', 'Long. de inserción en la funda (pulg)', 'pulg'], ['material_vaina', 'Material de la vaina/funda', 'mat'], ['cabezal', 'Cabezal / conexión', 'cab']]],
  ['Operación', [['rango_min', 'Rango mín. (°C)', 'n'], ['rango_max', 'Rango máx. (°C)', 'n']]]];
function campoSensor([k, et, tipo = 't', req], s) {
  const val = s?.[k] ?? '';
  const sel = (ops) => `<select name="${k}" ${req ? 'required' : ''}><option value=""></option>${ops.map(([v, t]) => `<option value="${v}" ${String(val) === String(v) ? 'selected' : ''}>${t}</option>`).join('')}</select>`;
  const ctl = tipo === 'sel' ? sel(Object.entries(TIPO_SENSOR)) : tipo === 'r0' ? sel([[100, '100 Ω (Pt100)'], [1000, '1000 Ω (Pt1000)']])
    : tipo === 'hilos' ? sel([[2, '2 hilos'], [3, '3 hilos'], [4, '4 hilos']]) : tipo === 'clase' ? sel([['AA', 'AA'], ['A', 'A'], ['B', 'B'], ['C', 'C'], ['Estándar', 'Estándar (menos exigente que C)'], ['NA', 'NA (no aplica)']])
    : SUGERENCIAS[tipo] ? `<input name="${k}" list="dl-${k}" value="${esc(val)}" ${req ? 'required' : ''} maxlength="80" ${tipo === 'pulg' ? 'placeholder="0.25, 1/4 o NA"' : tipo === 'mm' ? 'placeholder="6, 6.35 o NA"' : ''}><datalist id="dl-${k}">${SUGERENCIAS[tipo].map(o => `<option value="${esc(o)}">`).join('')}</datalist>`
    : `<input name="${k}" ${tipo === 'n' ? 'inputmode="decimal"' : ''} value="${esc(val)}" ${req ? 'required' : ''} maxlength="80">`;
  return `<label class="${req ? 'obligatorio' : ''}" data-campo="${k}">${et}${ctl}</label>`;
}
function formSensor(s, despues) {
  const f = dialogo(s ? 'Editar sensor' : 'Nuevo sensor', `<div class="form">
    ${CAMPOS_SENSOR.map(([g, cs]) => `<fieldset data-grupo="${g}"><legend>${g}</legend>${cs.map(c => campoSensor(c, s)).join('')}</fieldset>`).join('')}
    <label class="ancho">Notas<textarea name="notas" maxlength="1000">${esc(s?.notas || '')}</textarea></label></div>`, {
    ancho: 'min(900px, 96vw)', alGuardar: async fd => {
      const o = fdObj(fd);
      for (const k of ['r0', 'hilos', 'r_cable_ohm', 'cable_m', 'rango_min', 'rango_max']) o[k] = numO(o[k]);
      const r = s ? await api('api/sensores/' + s.id, { method: 'PUT', json: o }) : await api('api/sensores', { json: o });
      toast(s ? 'Sensor actualizado.' : 'Sensor registrado.');
      await despues?.(r);
    }
  });
  // Los campos eléctricos solo son obligatorios para RTD.
  const tipo = f.querySelector('[name=tipo]');
  const rtd = () => f.querySelectorAll('[data-grupo="Eléctrico (RTD)"] select').forEach(x => { x.required = tipo.value === 'RTD'; x.closest('label').classList.toggle('obligatorio', tipo.value === 'RTD'); });
  tipo.onchange = rtd; rtd();
}
async function sensores(v, _, prm) {
  const lista = await api('api/sensores?' + new URLSearchParams({ q: prm.q || '' }));
  const porTipo = prm.vista !== 'todos';
  const filaSensor = s => `<tr class="clic" data-ir="#/sensor/${s.id}"><td>${esc(nombreSensor(s))}</td><td class="mono">${serieTxt(s)}</td><td>${esc(s.elemento || s.tipo)}${s.hilos ? ` · ${s.hilos} hilos` : ''}</td>
      <td>${esc(s.clase || '—')}</td><td>${s.tid ? `<span class="mono">${esc(s.tag)}</span><div class="sub">${esc(s.central)}</div>` : chip('sin_prueba', 'Libre')}</td><td>${fFecha(s.modificado)}</td></tr>`;
  // Por tipo: fabricante + modelo + elemento + hilos + clase. Cada tipo se despliega para ver sus sensores.
  const grupos = [...lista.reduce((m, s) => { const k = [s.fabricante, s.modelo, s.elemento || s.tipo, s.hilos, s.clase].join('|'); (m.get(k) || m.set(k, []).get(k)).push(s); return m; }, new Map()).values()]
    .sort((a, b) => b.length - a.length || nombreSensor(a[0]).localeCompare(nombreSensor(b[0])));
  const tablaTipos = grupos.map((g, i) => {
    const s0 = g[0], inst = g.filter(s => s.tid), centrales = [...new Set(inst.map(s => s.central))].sort();
    return `<tr class="clic grupo" data-grupo="${i}"><td><span class="flecha-grupo">▸</span> <b>${esc(nombreSensor(s0))}</b></td>
        <td>${esc(s0.elemento || TIPO_SENSOR[s0.tipo] || s0.tipo)}${s0.hilos ? ` · ${s0.hilos} hilos` : ''}</td><td>${esc(s0.clase || '—')}</td>
        <td class="num"><b>${g.length}</b></td><td class="num">${inst.length}</td><td class="num">${g.length - inst.length || ''}</td><td class="sub">${centrales.map(esc).join(', ') || '—'}</td></tr>
      <tr class="detalle-grupo" data-detalle="${i}" hidden><td colspan="7"><table><thead><tr><th>Serie</th><th>Instalado en</th><th>Central</th><th>Modificado</th></tr></thead>
        <tbody>${g.map(s => `<tr class="clic" data-ir="#/sensor/${s.id}"><td class="mono">${serieTxt(s)}</td>
          <td>${s.tid ? `<span class="mono">${esc(s.tag)}</span>` : chip('sin_prueba', 'Libre')}</td><td>${esc(s.central || '')}</td><td>${fFecha(s.modificado)}</td></tr>`).join('')}</tbody></table></td></tr>`;
  }).join('');
  v.innerHTML = `<div class="cabecera"><h2>Sensores</h2>${YO.tecnico ? '<button class="primario" id="btnNuevo">Nuevo sensor</button>' : ''}</div>
    <form class="filtros tarjeta" id="fS"><label style="flex:1">Buscar<input name="q" value="${esc(prm.q || '')}" placeholder="Serie, fabricante, modelo o tag"></label>
      <label>Ver<select name="vista"><option value="">Por tipo de sensor</option><option value="todos" ${porTipo ? '' : 'selected'}>Todos los sensores</option></select></label>
      <button class="primario">Buscar</button><span class="sub">${porTipo ? `${grupos.length} tipos · ` : ''}${lista.length} sensores</span></form>
    <section class="tarjeta tabla-env">${porTipo
      ? `<table><thead><tr><th>Tipo de sensor</th><th>Elemento</th><th>Clase</th><th class="num">Cantidad</th><th class="num">Instalados</th><th class="num">Libres</th><th>Centrales</th></tr></thead>
         <tbody>${tablaTipos || '<tr><td colspan="7" class="vacio">Sin sensores registrados.</td></tr>'}</tbody></table>`
      : `<table><thead><tr><th>Fabricante / modelo</th><th>Serie</th><th>Tipo</th><th>Clase</th><th>Instalado en</th><th>Modificado</th></tr></thead><tbody>
         ${lista.map(filaSensor).join('') || '<tr><td colspan="6" class="vacio">Sin sensores registrados.</td></tr>'}</tbody></table>`}</section>`;
  $('#fS').onsubmit = e => { e.preventDefault(); location.hash = '#/sensores?' + new URLSearchParams([...new FormData(e.target)].filter(([, x]) => x)); };
  $('#fS [name=vista]').onchange = () => $('#fS').requestSubmit();
  v.querySelectorAll('tr.grupo').forEach(tr => tr.onclick = () => {
    const d = v.querySelector(`[data-detalle="${tr.dataset.grupo}"]`); d.hidden = !d.hidden;
    tr.querySelector('.flecha-grupo').textContent = d.hidden ? '▸' : '▾';
  });
  const bn = $('#btnNuevo'); if (bn) bn.onclick = () => formSensor(null, s => location.hash = '#/sensor/' + s.id);
  clicFilas(v);
}
async function sensor(v, [id]) {
  const d = await api('api/sensores/' + id);
  const s = d.sensor;
  const dd = (k, t, u = '') => s[k] != null && s[k] !== '' ? `<dt>${t}</dt><dd>${esc(s[k])}${u}</dd>` : '';
  tituloVista = `Sensor ${s.serie || 'n.º ' + s.id}`;
  v.innerHTML = `${migas('#/sensores', 'Sensores')}
    <div class="cabecera"><h2>${esc(nombreSensor(s))} · <span class="mono">${serieTxt(s)}</span></h2>${YO.tecnico ? '<button id="btnEditar">Editar datos</button>' : ''}</div>
    <div class="rejilla">
      <section class="tarjeta"><h3>Datos del sensor</h3><dl class="kv">
        <dt>Tipo</dt><dd>${esc(TIPO_SENSOR[s.tipo] || s.tipo)}</dd>${dd('elemento', 'Elemento')}${dd('r0', 'R0', ' Ω')}${dd('hilos', 'Hilos')}${dd('clase', 'Clase IEC 60751')}
        ${dd('r_cable_ohm', 'R de cable', ' Ω')}${dd('cable_m', 'Largo del cable', ' m')}${s.diametro_vaina_mm ? `<dt>Diámetro de vaina</dt><dd>${esc(/^na$/i.test(s.diametro_vaina_mm) ? 'NA' : s.diametro_vaina_mm + ' mm')}</dd>` : ''}${s.longitud_pulg ? `<dt>Longitud total</dt><dd>${esc(conPulg(s.longitud_pulg))}</dd>` : ''}
        ${s.insercion_pulg ? `<dt>Inserción en la funda</dt><dd>${esc(conPulg(s.insercion_pulg))}</dd>` : ''}${dd('material_vaina', 'Material vaina/funda')}${dd('cabezal', 'Cabezal')}
        ${s.rango_min != null || s.rango_max != null ? `<dt>Rango de operación</dt><dd>${fNum(s.rango_min, 0)} a ${fNum(s.rango_max, 0)} °C</dd>` : ''}
        ${dd('notas', 'Notas')}<dt>Registrado</dt><dd>${fFecha(s.creado)} · ${esc(s.creado_por)}</dd><dt>Modificado</dt><dd>${fFecha(s.modificado)} · ${esc(s.modificado_por)}</dd>
      </dl></section>
      <section class="tarjeta"><h3>Dónde estuvo instalado</h3>${d.instalaciones.length ? `<table><thead><tr><th>Tag</th><th>Desde</th><th>Hasta</th></tr></thead><tbody>
        ${d.instalaciones.map(i => `<tr class="clic" data-ir="#/tag/${i.tid}"><td class="mono">${esc(i.tag)}<div class="sub">${esc(i.central)}</div></td><td>${fFecha(i.desde)}</td><td>${i.hasta ? fFecha(i.hasta) : chip('al_dia', 'Actual')}</td></tr>`).join('')}
        </tbody></table>` : '<div class="vacio">Nunca se instaló en un tag (sensor libre).</div>'}</section>
    </div>
    <section class="tarjeta"><h3>Pruebas de este sensor</h3>${tablaPruebas(d.pruebas)}</section>`;
  const be = $('#btnEditar'); if (be) be.onclick = () => formSensor(s, () => navegar());
  clicFilas(v);
}

/* ================= Pruebas (lista con filtros) =================
   14-12-2026: el historial por rondas y unidades pasó a la pestaña Rondas; aquí, todas las pruebas para buscar y filtrar. */
async function pruebas(v, _, prm) {
  const q = new URLSearchParams(Object.entries({ central: prm.central, estado: prm.estado, ronda_id: prm.ronda_id, simuladas: 'true', limite: '2000' }).filter(([, x]) => x));
  const [todas, centrales, rondasL] = await Promise.all([api('api/pruebas?' + q), api('api/centrales'), api('api/rondas?cerradas=true')]);
  const anioP = p => String(new Date(p.inicio).getFullYear());
  const anios = [...new Set(todas.map(anioP))].sort().reverse();
  const sim = prm.simuladas === 'true' || prm.estado === 'simulada';
  const lista = todas.filter(p => (sim || !p.simulada) && (!prm.anio || anioP(p) === prm.anio) && (!prm.resultado || p.resultado === prm.resultado)
    && (!prm.unidad || (prm.unidad === 'sin' ? !p.tag_unidad : p.tag_unidad === prm.unidad)));
  const rondaSel = rondasL.find(r => String(r.id) === prm.ronda_id);
  const unidades = [...new Set(todas.map(p => p.tag_unidad).filter(Boolean))].sort((a, b) => (a === 'COM') - (b === 'COM') || a.localeCompare(b));
  const opc = (nombre, etiqueta, ops, val) => `<label>${etiqueta}<select name="${nombre}">${ops.map(([k, t]) => `<option value="${esc(k)}" ${String(k) === String(val || '') ? 'selected' : ''}>${esc(t)}</option>`).join('')}</select></label>`;
  v.innerHTML = `<div class="cabecera"><h2>Pruebas</h2><span class="sub">${lista.length} de ${todas.length}${todas.length >= 2000 ? ' (las 2000 más recientes)' : ''} · el historial por ronda y unidad está en <a href="#/rondas">Rondas</a></span></div>
    <form class="filtros tarjeta" id="fP">
      ${opc('central', 'Central', [['', 'Todas'], ...centrales.map(c => [c.central, c.central])], prm.central)}
      ${opc('unidad', 'Unidad', [['', 'Todas'], ...unidades.map(u => [u, HistorialRondas.NOMBRE_U(u)]), ['sin', 'Sin unidad / libres']], prm.unidad)}
      ${opc('ronda_id', 'Ronda', [['', 'Todas'], ['0', 'Fuera de ronda'], ...rondasL.filter(r => !prm.central || r.central === prm.central).map(r => [r.id, r.nombre])], prm.ronda_id)}
      ${opc('anio', 'Año', [['', 'Todos'], ...anios.map(a => [a, a])], prm.anio)}
      ${opc('estado', 'Estado', [['', 'Todos'], ...Object.entries(EST_PR)], prm.estado)}
      ${opc('resultado', 'Resultado', [['', 'Todos'], ...Object.entries(RES)], prm.resultado)}
      <label class="check"><input type="checkbox" name="simuladas" value="true" ${prm.simuladas === 'true' ? 'checked' : ''}> Incluir simuladas</label>
      ${rondaSel ? `<a href="#/rondas?central=${encodeURIComponent(rondaSel.central)}&ronda_id=${rondaSel.id}" class="sub">Ver ${esc(rondaSel.nombre)} por unidad →</a>` : ''}</form>
    <section class="tarjeta">${tablaPruebas(lista, true)}</section>`;
  $('#fP').onchange = e => location.hash = '#/pruebas?' + new URLSearchParams([...new FormData(e.currentTarget)].filter(([, x]) => x));
  clicFilas(v);
}

/* ================= Rondas (historial por central, año, ronda y unidad) ================= */
async function rondas(v, _, prm) {
  await HistorialRondas.vista(v, prm, {
    api, esc, fDia, fFecha, chip, chipRes, toast, admin: !!YO.admin, ruta: 'rondas', magnitud: 'temperatura', verSimuladas: YO.aprobar_simuladas,
    chipRonda: r => chip(r.estado, EST_RONDA[r.estado] || r.estado),
    porAprobar: p => p.estado === 'recibida' || (YO.aprobar_simuladas && p.estado === 'simulada'),
    tablaPruebas: ps => tablaPruebas(ps, false),
    accionesRonda: r => YO.admin ? `<a class="btn-informe" href="#/ronda/${r.id}" title="Informe general de la ronda: solo pruebas aprobadas"><span aria-hidden="true">📄</span> Informe general</a>`
      : `<a href="#/tags?central=${encodeURIComponent(r.central)}&ronda=${r.id}">Tags</a>`,
    alAbrirFila: recordarListaPruebas,
    alRecordar: () => { if (pila.length) pila[pila.length - 1].hash = location.hash; },
  });
}

const jsonSeguro = s => { try { return s ? JSON.parse(s) : null; } catch { return null; } };

// El informe de una prueba se arma con comun/informe.js, el mismo de la Estación: igual en pantalla y al imprimir.
function paqueteServidor(d) {
  const p = d.prueba;
  return { id: p.id, tipo: p.tipo, momento: p.momento, inicio: p.inicio, fin: p.fin, terminacion: p.terminacion, simulada: !!p.simulada,
    estacion: p.estacion, version_estacion: p.version_estacion, equipo: jsonSeguro(p.equipo_json) || {}, config: jsonSeguro(p.config_json) || {},
    sensor: jsonSeguro(p.sensor_json) || d.sensor || {}, clase_objetivo: p.clase_objetivo, resultado: p.resultado, notas: p.notas,
    fuera_ronda: !!p.fuera_ronda, motivo_fuera_ronda: p.motivo_fuera_ronda, ficha: jsonSeguro(p.ficha_json),
    puntos: d.puntos, muestras: d.muestras || [] };
}
const extraServidor = (p, cs = []) => ({ tag: p.tag_nombre, tid: p.tid, central: p.central, descripcion: p.tag_descripcion, tecnico: p.tecnico_nombre || p.tecnico,
  ronda: p.ronda_nombre, estado: p.estado, revisor: p.revisor_nombre || p.revisor, revisada: p.revisada, observaciones_ingeniero: p.observaciones, hash: p.hash,
  rev: p.rev || 0, correccion: cs.filter(k => k.estado === 'aplicada').slice(-1)[0] || null,
  urlFoto: n => `api/pruebas/${p.id}/fotos/${n}` });
/* ---- Corrección de pruebas (28-11-2026): tag equivocado, clase u observaciones. Lo medido no cambia; cada corrección es una revisión. ---- */
const ESTADO_CORR = { aplicada: 'Aplicada', pendiente: 'Por aprobar', rechazada: 'Rechazada' };
const RES_TXT = { cumple: 'Cumple', no_cumple: 'No cumple', sin_veredicto: 'Sin veredicto' };
function cambiosTxt(json) {
  let cs = []; try { cs = JSON.parse(json || '[]'); } catch { }
  return cs.map(([campo, antes, despues]) => {
    const f = x => x == null || x === '' ? '—' : campo === 'Resultado' ? (RES_TXT[x] || x) : x;
    return `<div><b>${esc(campo)}:</b> ${esc(f(antes))} → <b>${esc(f(despues))}</b></div>`;
  }).join('');
}
function correccionesHtml(p, cs) {
  const pend = cs.filter(k => k.estado === 'pendiente');
  const aviso = pend.length ? `<div class="aviso warn"><b>Corrección por aprobar</b>, solicitada por ${esc(pend[0].solicitante_nombre || pend[0].solicitante)} el ${fFecha(pend[0].solicitada)}.
      <div style="margin:6px 0">${cambiosTxt(pend[0].cambios_json)}</div><div>Motivo: ${esc(pend[0].motivo)}</div>
      <div class="sub" id="corrGrupo"></div>
      <div class="sub">La versión aprobada sigue vigente hasta que el ingeniero apruebe la corrección.</div></div>
      ${YO.admin ? `<form id="fCorr" data-grupo="${esc(pend[0].grupo)}"><label>Observaciones (obligatorias para rechazar)<textarea name="observaciones" maxlength="2000"></textarea></label>
        <div class="acciones"><button value="rechazar" class="peligro">Rechazar corrección</button><button value="aprobar" class="ok">Aprobar corrección</button></div></form>` : ''}` : '';
  const hist = cs.length ? `<div class="tabla-env"><table><thead><tr><th>Rev.</th><th>Estado</th><th>Cambios</th><th>Motivo</th><th>Solicitó</th><th>Revisó</th></tr></thead><tbody>
      ${cs.map(k => `<tr><td>${k.rev ?? '—'}</td><td>${chip(k.estado === 'aplicada' ? 'aprobada' : k.estado === 'pendiente' ? 'recibida' : 'rechazada', ESTADO_CORR[k.estado] || k.estado)}</td>
        <td>${cambiosTxt(k.cambios_json)}</td><td>${esc(k.motivo)}</td><td>${esc(k.solicitante_nombre || k.solicitante)}<div class="sub">${fFecha(k.solicitada)}</div></td>
        <td>${k.revisor ? `${esc(k.revisor_nombre || k.revisor)}<div class="sub">${fFecha(k.revisada)}</div>${k.observaciones ? `<div class="sub">${esc(k.observaciones)}</div>` : ''}` : '<span class="tenue">—</span>'}</td></tr>`).join('')}
      </tbody></table></div>` : '';
  // 15-12-2026: el botón «Corregir» está arriba, en la fila de acciones (como en presión).
  return `${aviso}${hist}${!cs.length ? '<div class="sub">Sin correcciones.</div>' : ''}`;
}
/* Corregir una prueba (#/corregir/ID): la misma pantalla de "Preparar prueba" de la Estación, llena con los datos de la prueba.
   Se corrige el tag (toma el sensor instalado en ese tag), los datos del sensor (también en el catálogo), la ficha y las observaciones;
   las fotos de la prueba no se quitan (son evidencia), solo se agregan. Lo medido no cambia: queda una revisión nueva con su motivo. */
const REV_VISUAL = [['vaina', 'Vaina / funda', 'Sin golpes, dobleces ni corrosión'], ['cabezal', 'Cabezal y borneras', 'Tapa, borneras y prensaestopas en buen estado'], ['cable', 'Cable y conexión', 'Aislamiento sin cortes; conexión firme']];
const OPC_REV = [['bien', 'Bien'], ['danado', 'Con daño'], ['na', 'No aplica']];
const reducirFoto = archivo => new Promise((ok, mal) => {
  const img = new Image(), url = URL.createObjectURL(archivo);
  img.onload = () => {
    // 15-12-2026: una foto vertical se guarda horizontal (girada 90° a la derecha).
    const k = Math.min(1, 1600 / Math.max(img.width, img.height)), w = Math.round(img.width * k), h = Math.round(img.height * k), vertical = img.height > img.width * 1.15;
    const c = document.createElement('canvas'); c.width = vertical ? h : w; c.height = vertical ? w : h;
    const g = c.getContext('2d'); if (vertical) { g.translate(c.width, 0); g.rotate(Math.PI / 2); }
    g.drawImage(img, 0, 0, w, h); URL.revokeObjectURL(url); ok(c.toDataURL('image/jpeg', 0.85));
  };
  img.onerror = () => { URL.revokeObjectURL(url); mal(new Error('No se pudo leer la imagen.')); };
  img.src = url;
});
// Gira una imagen (URL o data URL) 90° a la derecha.
async function girarFoto(src) {
  const img = new Image(); img.src = src; await img.decode();
  const c = document.createElement('canvas'); c.width = img.naturalHeight; c.height = img.naturalWidth;
  const g = c.getContext('2d'); g.translate(c.width, 0); g.rotate(Math.PI / 2); g.drawImage(img, 0, 0);
  return c.toDataURL('image/jpeg', 0.9);
}
const elegirArchivo = () => new Promise(res => { const i = document.createElement('input'); i.type = 'file'; i.accept = 'image/*'; i.onchange = () => res(i.files[0]); i.click(); });
async function enviarCorreccion(id, cuerpo, destino, conflicto = null) {
  const r = await fetch(`api/pruebas/${id}/corregir`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ ...cuerpo, conflicto }) });
  const d = await r.json().catch(() => ({}));
  if (r.status === 409 && d.conflicto && !conflicto) {
    const o = d.conflicto, dest = destino || 'Ese tag';
    if (confirm(`${dest} ya tiene otra prueba en esta ronda (${fFecha(o.inicio)}, ${EST_PR[o.estado] || o.estado}).\n\nAceptar = INTERCAMBIAR: esa prueba pasa a ${d.tag_anterior || 'el tag actual'} (lo típico cuando se confundieron dos tags).\nCancelar = ver la otra opción.`))
      return enviarCorreccion(id, cuerpo, destino, 'intercambiar');
    if (confirm(`¿Dejar las dos pruebas en ${dest}?`)) return enviarCorreccion(id, cuerpo, destino, 'dejar');
    return false;
  }
  if (!r.ok) throw new Error(d.error || 'Error ' + r.status);
  return d;
}
async function corregir(v, [id]) {
  const d = await api('api/pruebas/' + id);
  const p = d.prueba;
  tituloVista = 'Corregir prueba';
  if (!YO.tecnico) { v.innerHTML = '<div class="aviso warn">Solo técnicos y administradores corrigen pruebas.</div>'; return; }
  if (p.estado === 'anulada') { v.innerHTML = `${migas('#/prueba/' + id, 'Prueba')}<div class="aviso warn">Esta prueba está anulada: restáurela antes de corregirla.</div>`; return; }
  if (p.estado === 'rechazada' && !YO.admin) { v.innerHTML = `${migas('#/prueba/' + id, 'Prueba')}<div class="aviso warn">Esta prueba fue rechazada: no se corrige, hay que repetirla.</div>`; return; }
  if ((d.correcciones || []).some(k => k.estado === 'pendiente')) { v.innerHTML = `${migas('#/prueba/' + id, 'Prueba')}<div class="aviso warn">Esta prueba ya tiene una corrección esperando la aprobación del ingeniero.</div>`; return; }
  let f0 = {}; try { f0 = JSON.parse(p.ficha_json || '{}') || {}; } catch { }
  const centrales = await api('api/centrales');
  // cf: cambios a las fotos que ya están (solo administradores): n → { accion: girar | reemplazar | quitar, datos }.
  const st = { tid: p.tid, central: p.central, sensor: d.sensor, tags: p.central ? await api('api/tags?central=' + encodeURIComponent(p.central)) : [], fotos: [], cf: {} };
  const pintar = (prev = null) => {
    const s = st.sensor, val = (k, x) => prev ? prev[k] : x, ss = prev?.sensor || s;
    v.innerHTML = `${migas('#/prueba/' + id, 'Prueba')}
      <div class="cabecera"><h2>Corregir prueba · <span class="mono">${esc(p.tag_nombre || 'Prueba libre')}</span></h2>${chipPr(p)}</div>
      <div class="aviso warn"><b>Corrigiendo la prueba del ${fFecha(p.inicio)}</b> (${esc(tipoTxt(p))} · ${esc(RES[p.resultado] || p.resultado || '')}). <b>No se mide de nuevo:</b>
        lo medido queda igual; se corrigen el tag, los datos del sensor y la ficha, y queda como una revisión nueva con su motivo.
        ${p.estado === 'aprobada' ? (YO.admin ? '<br>Ya está <b>aprobada</b>: como administrador, la corrección se aplica de una vez; la prueba sigue aprobada y el informe sale como revisión nueva (el anterior queda en «Sustituidos»).'
          : '<br>Como ya está <b>aprobada</b>, la corrección necesita la aprobación del ingeniero; mientras tanto sigue vigente la versión aprobada.') : ''}</div>
      <form id="fCorregir" novalidate>
        <section class="tarjeta"><h3>0 · Tag de la prueba</h3><div class="form">
          <label>Central<select id="cCentral">${centrales.map(c => `<option${c.central === st.central ? ' selected' : ''}>${esc(c.central)}</option>`).join('')}</select></label>
          <label class="ancho">Tag correcto<select id="cTag">${st.tags.some(x => x.tid === st.tid) ? '' : '<option value="">— Elija el tag —</option>'}${st.tags.map(x => `<option value="${x.tid}"${x.tid === st.tid ? ' selected' : ''}>${esc(x.tag)} · ${esc(x.descripcion || '')}</option>`).join('')}</select></label></div>
          <div class="sub">${st.tid !== p.tid ? `<b>Antes: ${esc(p.tag_nombre || 'sin tag')}.</b> ` : ''}${p.ronda_id ? `<b>La ronda no se cambia:</b> el tag tiene que ser de la ronda ${esc(p.ronda_nombre || "")}. ` : ""}Si elige otro tag, la prueba toma el sensor instalado en ese tag. Si ese tag ya tiene una prueba en la ronda, se le preguntará si intercambiarlas.</div></section>
        <section class="tarjeta"><h3>1 · Datos técnicos del sensor</h3>
          <div class="sub" style="margin-bottom:8px">Si corrige un dato del sensor, se corrige también en el <b>catálogo</b> (afecta las pruebas futuras de este sensor). La clase de aquí es la que se usa para evaluar la prueba (NA = clase C).</div>
          ${s ? `<div class="form">${CAMPOS_SENSOR.map(([g, cs]) => `<fieldset><legend>${g}</legend>${cs.map(c => campoSensor(c, ss)).join('')}</fieldset>`).join('')}
            <label class="ancho">Notas del sensor<textarea name="notas_sensor" maxlength="1000">${esc(ss.notas || '')}</textarea></label></div>` : '<div class="aviso warn">Ese tag no tiene sensor instalado.</div>'}
          <div class="form" style="margin-top:8px">
            <div class="ancho"><b>¿Se cambió el sensor o es el mismo que tenía el tag?</b>
              ${[['mismo', 'Es el mismo sensor'], ['cambiado', 'Se cambió por otro']].map(([x, t]) => `<label class="check"><input type="radio" name="sensorCambio" value="${x}" ${val('sensorCambio', f0.sensor_cambiado == null ? '' : f0.sensor_cambiado ? 'cambiado' : 'mismo') === x ? 'checked' : ''}> ${t}</label>`).join('')}</div>
            <label class="check ancho"><input type="checkbox" name="serieOk" ${val('serieOk', !!f0.serie_confirmada) ? 'checked' : ''}> Se verificó en el sensor físico que su serie es la de arriba <span class="sub">(solo si el sensor trae serie)</span></label>
            <label class="check ancho"><input type="checkbox" name="dimOk" ${val('dimOk', !!f0.dimensiones_confirmadas) ? 'checked' : ''}> Las dimensiones corresponden al sensor</label></div></section>
        <section class="tarjeta"><h3>2 · Inspección del sensor</h3>
          <div class="sub">${YO.admin ? 'Fotos de la prueba: puede girarlas, cambiarlas o quitarlas (la foto anterior queda guardada)' : 'Fotos de la prueba (no se pueden quitar: son evidencia)'}</div>
          <div class="fotos-corr">${(f0.fotos || []).map(x => { const c = st.cf[x.n]; return YO.admin
            ? `<span class="foto-nueva${c?.accion === 'quitar' ? ' quitada' : ''}"><img src="${c?.datos || `api/pruebas/${id}/fotos/${x.n}`}" alt="Foto ${x.n}"><span class="foto-acc">
                <button type="button" data-girar="${x.n}" title="Girar 90° a la derecha">↻</button><button type="button" data-cambiar="${x.n}" title="Reemplazar por otra imagen">Cambiar</button>
                <button type="button" data-qfoto="${x.n}" title="${c?.accion === 'quitar' ? 'Volver a ponerla' : 'Quitar del informe'}">${c?.accion === 'quitar' ? 'Deshacer' : '✕'}</button></span></span>`
            : `<a href="api/pruebas/${id}/fotos/${x.n}" target="_blank" rel="noopener"><img src="api/pruebas/${id}/fotos/${x.n}" alt="Foto ${x.n}"></a>`; }).join('') || '<span class="tenue">Sin fotos.</span>'}</div>
          <div class="sub">Fotos nuevas (hasta 3)</div>
          <div class="fotos-corr">${st.fotos.map((u, i) => `<span class="foto-nueva"><img src="${u}" alt="Foto nueva ${i + 1}"><button type="button" data-quitar="${i}" title="Quitar">✕</button></span>`).join('')}</div>
          <div class="acciones" style="justify-content:flex-start"><button type="button" id="cAgregarFoto" ${st.fotos.length >= 3 ? 'disabled' : ''}>Agregar foto…</button><input type="file" id="cArchivo" accept="image/*" multiple hidden></div>
          <table class="tabla-rev"><tbody>${REV_VISUAL.map(([k, et, ay]) => `<tr><td><b>${et}</b><div class="sub">${ay}</div></td><td>${OPC_REV.map(([x, t]) => `<label class="check"><input type="radio" name="rev_${k}" value="${x}" ${val('rev_' + k, f0.revision?.[k]) === x ? 'checked' : ''}> ${t}</label>`).join(' ')}</td></tr>`).join('')}</tbody></table>
          <div class="form"><label class="ancho obligatorio">Observaciones del sensor<textarea name="observaciones" maxlength="2000">${esc(val('observaciones', f0.observaciones || ''))}</textarea></label></div></section>
        <section class="tarjeta"><h3>3 · Informe y motivo</h3><div class="form">
          <label class="ancho">Observaciones del técnico (las del informe)<textarea name="notas" maxlength="2000">${esc(val('notas', p.notas || ''))}</textarea></label>
          <label class="ancho obligatorio">Motivo de la corrección<textarea name="motivo" maxlength="1000" placeholder="Ej.: se confundieron los sensores de METAL y ACEITE al asignar la prueba">${esc(val('motivo', ''))}</textarea></label></div>
          <div class="msg-error" id="cErr"></div>
          <div class="acciones"><a class="boton" href="#/prueba/${id}">Cancelar</a><button class="primario" id="cEnviar">Enviar corrección</button></div></section>
      </form>`;
    const f = $('#fCorregir');
    const leer = () => {
      const o = {}; for (const [, cs] of CAMPOS_SENSOR) for (const [k] of cs) o[k] = String(f.querySelector(`[name="${k}"]`)?.value ?? '').trim();
      for (const k of ['r0', 'hilos', 'r_cable_ohm', 'cable_m', 'rango_min', 'rango_max']) o[k] = numO(o[k]);
      o.notas = String(f.notas_sensor?.value ?? '').trim();
      return { sensor: st.sensor ? { ...st.sensor, ...o } : null, sensorCambio: f.querySelector('[name=sensorCambio]:checked')?.value || '', serieOk: f.serieOk.checked, dimOk: f.dimOk.checked,
        ...Object.fromEntries(REV_VISUAL.map(([k]) => ['rev_' + k, f.querySelector(`[name=rev_${k}]:checked`)?.value || ''])),
        observaciones: f.observaciones.value, notas: f.notas.value, motivo: f.motivo.value };
    };
    $('#cCentral').onchange = async () => { const pv = leer(); st.central = $('#cCentral').value; st.tags = await api('api/tags?central=' + encodeURIComponent(st.central)); pintar(pv); };
    $('#cTag').onchange = async () => {
      const pv = leer(), tid = $('#cTag').value;
      if (!tid) { st.tid = null; pintar(pv); return; }
      const t = await api('api/tags/' + tid), act = (t.instalaciones || []).find(i => !i.hasta);
      if (!act) { toast('Ese tag no tiene un sensor instalado: regístrelo primero en el tag.', true); $('#cTag').value = st.tid || ''; return; }
      st.tid = tid; st.sensor = tid === p.tid ? d.sensor : (await api('api/sensores/' + act.sensor_id)).sensor;
      delete pv.sensor; pintar(pv);
    };
    $('#cAgregarFoto').onclick = () => $('#cArchivo').click();
    $('#cArchivo').onchange = async ev => {
      const pv = leer();
      for (const a of [...ev.target.files]) { if (st.fotos.length >= 3) break; try { st.fotos.push(await reducirFoto(a)); } catch (e) { toast(e.message, true); } }
      pintar(pv);
    };
    v.querySelectorAll('[data-quitar]').forEach(b => b.onclick = () => { const pv = leer(); st.fotos.splice(+b.dataset.quitar, 1); pintar(pv); });
    // Fotos que ya están (administradores): girar, cambiar o quitar.
    v.querySelectorAll('[data-girar],[data-cambiar],[data-qfoto]').forEach(b => b.onclick = async () => {
      const pv = leer();
      try {
        if (b.dataset.girar) { const n = b.dataset.girar, c = st.cf[n]; st.cf[n] = { accion: c?.accion === 'reemplazar' ? 'reemplazar' : 'girar', datos: await girarFoto(c?.datos || `api/pruebas/${id}/fotos/${n}`) }; }
        if (b.dataset.cambiar) { const a = await elegirArchivo(); if (a) st.cf[b.dataset.cambiar] = { accion: 'reemplazar', datos: await reducirFoto(a) }; }
        if (b.dataset.qfoto) { const n = b.dataset.qfoto; if (st.cf[n]?.accion === 'quitar') delete st.cf[n]; else st.cf[n] = { accion: 'quitar' }; }
      } catch (e) { toast('No se pudo procesar la imagen: ' + e.message, true); }
      pintar(pv);
    });
    f.onsubmit = async ev => {
      ev.preventDefault();
      const x = leer(), err = $('#cErr'); err.textContent = '';
      const falta = [];
      if (!st.tid && p.tid) falta.push('el tag correcto');
      if (REV_VISUAL.some(([k]) => !x['rev_' + k])) falta.push('la revisión visual completa');
      if (x.observaciones.trim().length < 3) falta.push('las observaciones del sensor (o “Sin observaciones.”)');
      if (x.motivo.trim().length < 5) falta.push('el motivo de la corrección');
      if (falta.length) { err.textContent = 'Falta: ' + falta.join(', ') + '.'; return; }
      const btn = $('#cEnviar'); btn.disabled = true;
      try {
        const cuerpo = { motivo: x.motivo.trim() };
        // Datos del sensor corregidos: se guardan en el catálogo y la prueba toma esa versión.
        const s = st.sensor, cambios = s && [...CAMPOS_SENSOR.flatMap(([, cs]) => cs.map(c => c[0])), 'notas'].some(k => String(x.sensor[k] ?? '') !== String(s[k] ?? ''));
        if (cambios) { st.sensor = await api('api/sensores/' + s.id, { method: 'PUT', json: x.sensor }); cuerpo.actualizar_sensor = true; }
        if (st.tid !== p.tid) cuerpo.tid = st.tid;
        if (x.notas.trim() !== (p.notas || '')) cuerpo.notas = x.notas.trim();
        const fi = {}, rev = {};
        if (x.observaciones.trim() !== (f0.observaciones || '')) fi.observaciones = x.observaciones.trim();
        for (const [k] of REV_VISUAL) if (x['rev_' + k] !== f0.revision?.[k]) rev[k] = x['rev_' + k];
        if (Object.keys(rev).length) fi.revision = rev;
        if (x.serieOk !== !!f0.serie_confirmada) fi.serie_confirmada = x.serieOk;
        if (x.dimOk !== !!f0.dimensiones_confirmadas) fi.dimensiones_confirmadas = x.dimOk;
        const sc = x.sensorCambio ? x.sensorCambio === 'cambiado' : null; if (sc !== null && sc !== f0.sensor_cambiado) fi.sensor_cambiado = sc;
        if (Object.keys(fi).length) cuerpo.ficha = fi;
        if (st.fotos.length) cuerpo.fotos = st.fotos.map(u => ({ datos: u }));
        const cf = Object.entries(st.cf).map(([n, c]) => ({ n: +n, accion: c.accion, datos: c.datos || null }));
        if (cf.length) cuerpo.cambios_fotos = cf;
        if (Object.keys(cuerpo).length === 1) { err.textContent = 'No cambió nada: corrija algún dato antes de enviar.'; return; }
        const r = await enviarCorreccion(id, cuerpo, $('#cTag').selectedOptions[0]?.textContent.split(' · ')[0]);
        if (r === false) return;
        toast(r.estado === 'pendiente' ? 'Corrección enviada: espera la aprobación del ingeniero.' : r.pruebas > 1 ? 'Pruebas intercambiadas y corregidas.' : 'Prueba corregida.');
        location.hash = '#/prueba/' + id;
      } catch (e) { err.textContent = e.message; }
      finally { btn.disabled = false; }
    };
  };
  pintar();
}
/* Prueba (15-12-2026): MISMA vista que presión (/cp): título con el tag, estado, ‹ n de m ›, «Abrir aparte» y «Descargar PDF»;
   debajo, la fila de acciones del ingeniero (Aprobar, Rechazar, Editar observaciones, Corregir, Anular / Restaurar); luego el
   informe (lo mismo que el PDF) y, plegados, los datos de la prueba (envíos, descartes, correcciones). */
async function prueba(v, [id]) {
  const d = await api('api/pruebas/' + id + '?muestras=true');
  const p = d.prueba, pq = paqueteServidor(d), cs = d.correcciones || [], pend = cs.filter(k => k.estado === 'pendiente');
  // Para revisar con contexto: pruebas de este tag que se descartaron en los 30 días previos a esta.
  const previos = p.tid ? await api(`api/descartes?${new URLSearchParams({ tid: p.tid, hasta: p.inicio, dias: 30 })}`).catch(() => []) : [];
  const nav = await vecinosPrueba(p);
  tituloVista = `Prueba ${fDia(p.inicio)}`;
  const revisable = YO.admin && (p.estado === 'recibida' || (p.estado === 'simulada' && YO.aprobar_simuladas));
  // Corregir: el administrador directo (también una rechazada); el técnico propone (si está aprobada, la aprueba el ingeniero).
  const corregible = p.estado !== 'anulada' && !pend.length && (YO.admin || (YO.tecnico && p.estado !== 'rechazada'));
  const acciones = YO.admin ? (p.estado === 'anulada' ? '<button type="button" id="btnRestaurar">Restaurar</button>'
      : `${revisable ? '<button type="button" class="ok" id="btnAprobar">Aprobar</button>' : ''}
        ${revisable || p.estado === 'aprobada' ? `<button type="button" class="peligro" id="btnRechazar"${p.estado === 'aprobada' ? ' title="La prueba ya está aprobada: al rechazarla sale del informe general de su ronda"' : ''}>Rechazar</button>` : ''}
        <button type="button" id="btnObs">${p.observaciones ? 'Editar observaciones' : 'Agregar observaciones'}</button>
        ${corregible ? '<button type="button" id="btnCorregir" title="Tag, sensor, ficha, observaciones y fotos (lo medido y la ronda no cambian)">Corregir</button>' : ''}
        <button type="button" class="peligro" id="btnAnular" title="La prueba no se borra: queda guardada y se puede restaurar">Anular</button>`)
    : corregible ? `<button type="button" id="btnCorregir" title="${p.estado === 'aprobada' ? 'Como ya está aprobada, la corrección necesita la aprobación del ingeniero' : 'Tag, sensor, ficha y observaciones'}">Corregir</button>` : '';
  const avisoSim = p.estado === 'simulada' && YO.aprobar_simuladas ? '<div class="aviso info"><b>Modo práctica:</b> la configuración permite aprobar pruebas simuladas (<span class="mono">PermitirAprobarSimuladas</span>). Si se aprueba, cuenta para el vencimiento del tag como una prueba real.</div>' : '';
  v.innerHTML = `${migas('#/pruebas', 'Pruebas')}
    <div class="cabecera"><h2>Prueba ${esc((TIPO[p.tipo] || p.tipo).toLowerCase())}${p.momento ? ' ' + esc(MOMENTO[p.momento] || p.momento) : ''} · ${esc(p.tag_nombre || 'sin tag')}</h2>${chipRes(p.resultado)} ${chipPr(p)}${p.simulada ? ' ' + chip('simulada', 'Simulada') : ''}
      ${nav ? `<span class="nav-pruebas no-imprimir"><button type="button" id="btnPruebaAnt" ${nav.ant ? '' : 'disabled'} title="Prueba anterior de la lista (tecla ←)" aria-label="Prueba anterior">‹</button>
        <span class="sub">${nav.i + 1} de ${nav.n}</span><button type="button" id="btnPruebaSig" ${nav.sig ? '' : 'disabled'} title="Prueba siguiente de la lista (tecla →)" aria-label="Prueba siguiente">›</button></span>` : ''}
      <span class="fila no-imprimir"><a class="btn-informe" href="api/pruebas/${p.id}/informe.pdf" target="_blank" rel="noopener" title="El informe en PDF, en una pestaña nueva">Abrir aparte</a><a class="primario btn-informe" href="api/pruebas/${p.id}/informe.pdf?descargar=true">Descargar PDF</a></span></div>
    ${acciones.trim() ? `<div class="acciones no-imprimir">${acciones}</div>` : ''}
    ${previos.length ? `<div class="aviso warn no-imprimir">Antes de esta prueba se descartaron <b>${previos.length} prueba${previos.length > 1 ? 's' : ''} de este tag</b> en los 30 días previos
      (${previos.filter(x => x.resultado === 'no_cumple').length} con resultado “no cumple”): ver «Descartes» en los datos de la prueba, abajo.</div>` : ''}
    ${p.previa_instalacion ? '<div class="aviso info">Prueba <b>previa a la instalación</b>: el sensor se instaló en el tag después de esta prueba.</div>' : ''}
    ${p.estado === 'anulada' ? `<div class="aviso err"><b>Prueba anulada</b> por ${esc(p.anulada_por || '')} el ${fFecha(p.anulada_el)} (estaba ${esc(EST_PR[p.estado_previo] || p.estado_previo || '')}). Motivo: ${esc(p.motivo_anulacion || '')}. No aparece en listas, rondas ni informes.</div>` : ''}
    ${avisoSim}
    ${!p.tid ? `<div class="aviso warn no-imprimir">Prueba libre: todavía no está asociada a un tag. ${YO.tecnico ? '<button type="button" id="btnAsociar">Asociar a un tag</button>' : ''}</div>` : ''}
    ${p.estado === 'recibida' && !YO.admin ? '<div class="sub">Pendiente de aprobación por un administrador.</div>' : ''}
    ${pend.length ? `<section class="tarjeta no-imprimir" id="correcciones"><h3>Corrección por aprobar</h3>${correccionesHtml(p, pend)}</section>` : ''}
    <div class="informe-ct informe-panel">${GestorCTInforme.html(pq, extraServidor(p, cs))}</div>
    <details class="datos-prueba no-imprimir"><summary><b>Datos de la prueba</b> <span class="sub">envíos${previos.length ? ', descartes' : ''}${cs.length ? ', correcciones' : ''}</span></summary>
      <div class="tarjeta"><dl class="kv">
        <dt>Tag</dt><dd>${p.tid ? `<a href="#/tag/${p.tid}">${esc(p.tag_nombre || p.tid)}</a> · ${esc(p.central || '')}` : '—'}</dd>
        <dt>Sensor</dt><dd><a href="#/sensor/${p.sensor_id}">Ver el sensor</a></dd>
        <dt>Ronda</dt><dd>${p.ronda_id ? esc(p.ronda_nombre || '#' + p.ronda_id) : p.fuera_ronda ? `<b>Fuera de ronda</b>: ${esc(p.motivo_fuera_ronda || '')}` : '—'}</dd>
        <dt>Recibida</dt><dd>${fFecha(p.recibida)}</dd>
        ${p.revisor ? `<dt>Revisión</dt><dd>${esc(p.revisor_nombre || p.revisor)} · ${fFecha(p.revisada)}</dd>` : ''}
        <dt>Huella SHA-256</dt><dd class="mono" style="word-break:break-all">${esc(p.hash || '')}</dd></dl></div>
      ${previos.length ? `<div class="tarjeta"><h3>Descartes del mismo tag en los 30 días anteriores</h3>${tablaDescartes(previos)}</div>` : ''}
      ${cs.length ? `<div class="tarjeta"><h3>Correcciones</h3>${correccionesHtml(p, cs.filter(k => k.estado !== 'pendiente'))}</div>` : ''}
      <div class="tarjeta"><h3>Envíos</h3><table><thead><tr><th>Recibido</th><th>Cuenta</th><th class="num">Bytes</th><th>Resultado</th></tr></thead><tbody>
        ${d.envios.map(e => `<tr><td>${fFecha(e.recibido)}</td><td>${esc(e.cuenta || '')}</td><td class="num">${e.bytes ?? ''}</td><td>${esc(e.resultado || '')}</td></tr>`).join('')}</tbody></table></div>
    </details>`;
  if (nav) { $('#btnPruebaAnt').onclick = () => irAPrueba(nav.ant); $('#btnPruebaSig').onclick = () => irAPrueba(nav.sig); }
  $('#btnCorregir')?.addEventListener('click', () => location.hash = '#/corregir/' + id);
  $('#btnAsociar')?.addEventListener('click', () => asociar(p));
  const fc = $('#fCorr');
  if (fc) {
    // Intercambio: se revisa junto con la corrección de la otra prueba.
    api('api/correcciones?pendientes=true').then(ks => {
      const otras = ks.filter(k => k.grupo === fc.dataset.grupo && k.prueba_id !== id);
      if (otras.length) $('#corrGrupo').innerHTML = `Se revisa junto con la corrección de: ${otras.map(k => `<a href="#/prueba/${k.prueba_id}">${esc(k.tag_nombre || 'otra prueba')}</a>`).join(', ')} (intercambio).`;
    }).catch(() => { });
    fc.onsubmit = async e => {
      e.preventDefault();
      const decision = e.submitter.value, obs = fc.observaciones.value.trim();
      if (decision === 'aprobar' && !confirm('¿Aprobar la corrección? El informe pasa a una revisión nueva y el anterior queda como sustituido.')) return;
      try { await api(`api/correcciones/${fc.dataset.grupo}/revisar`, { json: { decision, observaciones: obs } }); toast(decision === 'aprobar' ? 'Corrección aprobada.' : 'Corrección rechazada.'); navegar(); }
      catch (er) { toast(er.message, true); }
    };
  }
  const obsPrev = esc(p.observaciones || '');
  const revisar = async (decision, obs) => { await api(`api/pruebas/${id}/revisar`, { json: { decision, observaciones: obs } }); toast(decision === 'aprobar' ? 'Prueba aprobada.' : 'Prueba rechazada.'); navegar(); };
  // 14-12-2026: para aprobar, el comentario del ingeniero es obligatorio (sale en el informe, en «Revisión del ingeniero»).
  // Si no hay nada escrito, el cuadro trae «Aprobado sin observaciones.» (se puede cambiar); el botón lo vuelve a poner.
  $('#btnAprobar')?.addEventListener('click', () => {
    const fa = dialogo('Aprobar la prueba', `<label class="obligatorio">Comentario del ingeniero<textarea name="o" rows="6" minlength="3" maxlength="2000" required>${obsPrev || SIN_OBS}</textarea></label>
      <p class="sub">Obligatorio para aprobar. Aparece en el informe, en «Revisión del ingeniero». Al aprobar, lo medido ya no se puede modificar (el comentario sí). <button type="button" id="bSinObs">${SIN_OBS}</button></p>`,
      { ok: 'Aprobar', ancho: '640px', alGuardar: fd => revisar('aprobar', fd.get('o')) });
    fa.querySelector('#bSinObs').onclick = () => { fa.o.value = SIN_OBS; fa.o.focus(); };
  });
  $('#btnRechazar')?.addEventListener('click', () => dialogo('Rechazar la prueba', `${p.estado === 'aprobada' ? `<div class="aviso warn">La prueba <b>ya está aprobada</b>. Al rechazarla sale del informe general de su ronda,
      el tag vuelve a quedar pendiente y su informe archivado pasa a «Retirados» (no se borra).</div>` : ''}<label class="obligatorio">Motivo del rechazo<textarea name="o" rows="5" minlength="3" maxlength="2000" required>${p.estado === 'aprobada' ? '' : obsPrev}</textarea></label>`,
    { ok: 'Rechazar', ancho: '600px', alGuardar: fd => revisar('rechazar', fd.get('o')) }));
  $('#btnObs')?.addEventListener('click', () => dialogo('Observaciones del ingeniero',
    `<label>Observaciones<textarea name="o" rows="8" maxlength="2000">${obsPrev}</textarea></label>
     <p class="sub">Aparecen en el informe, en «Revisión del ingeniero». No cambian lo medido ni el resultado; el cambio queda en la bitácora.${p.estado === 'aprobada' ? ' El informe archivado de la ronda se vuelve a generar y el anterior queda en «Sustituidos».' : ''}</p>`,
    { ok: 'Guardar', ancho: '640px', alGuardar: async fd => { await api(`api/pruebas/${id}/observaciones`, { method: 'PUT', json: { observaciones: fd.get('o') } }); toast('Observaciones guardadas.'); navegar(); } }));
  $('#btnAnular')?.addEventListener('click', () => dialogo('Anular la prueba', `<div class="aviso warn">La prueba <b>no se borra</b>: sale de las listas, de la ronda y de los informes, y queda guardada con su motivo. Se puede restaurar.</div>
      <label class="obligatorio">Motivo de la anulación<textarea name="m" rows="4" minlength="5" maxlength="1000" required></textarea></label>`,
    { ok: 'Anular', ancho: '560px', alGuardar: async fd => { await api(`api/pruebas/${id}/anular`, { json: { motivo: fd.get('m') } }); toast('Prueba anulada.'); navegar(); } }));
  $('#btnRestaurar')?.addEventListener('click', async () => {
    if (!confirm(`¿Restaurar la prueba? Vuelve a quedar ${EST_PR[p.estado_previo] || p.estado_previo || 'por aprobar'}.`)) return;
    try { await api(`api/pruebas/${id}/restaurar`, { method: 'POST' }); toast('Prueba restaurada.'); navegar(); } catch (er) { toast(er.message, true); }
  });
}async function asociar(p) {
  const centrales = await api('api/centrales');
  const f = dialogo('Asociar la prueba a un tag', `<div class="form">
      <label>Central<select name="central">${centrales.map(c => `<option>${esc(c.central)}</option>`).join('')}</select></label>
      <label class="ancho">Tag<select name="tid" required></select></label>
      <label class="check ancho"><input type="checkbox" name="instalar" checked> Registrar además que este sensor quedó instalado en el tag</label></div>`, {
    ok: 'Asociar', alGuardar: async fd => { await api(`api/pruebas/${p.id}/asociar`, { json: { tid: fd.get('tid'), instalar: fd.get('instalar') === 'on' } }); toast('Prueba asociada.'); navegar(); }
  });
  const cargar = async () => { const ts = await api('api/tags?central=' + encodeURIComponent(f.central.value)); f.tid.innerHTML = ts.map(t => `<option value="${t.tid}">${esc(t.tag)} · ${esc(t.descripcion || '')}</option>`).join(''); };
  f.central.onchange = cargar; cargar();
}

/* ================= Calendario y rondas (admins) ================= */
async function calendario(v, _, prm) {
  if (!YO.admin) { v.innerHTML = '<div class="aviso warn">Solo para administradores.</div>'; return; }
  const mes = prm.mes || hoyISO().slice(0, 7);
  const [d, todas, usuarios] = await Promise.all([api('api/calendario?mes=' + mes), api('api/rondas?cerradas=true'), api('api/usuarios')]);
  const tecnicos = usuarios.filter(u => u.rol !== 'sin_acceso');
  const [a, m] = mes.split('-').map(Number);
  const primero = new Date(a, m - 1, 1), offset = (primero.getDay() + 6) % 7, dias = new Date(a, m, 0).getDate();
  const iso = dd => `${a}-${String(m).padStart(2, '0')}-${String(dd).padStart(2, '0')}`;
  const celdas = [];
  for (let i = 0; i < offset; i++) celdas.push('<div class="fuera"></div>');
  for (let dd = 1; dd <= dias; dd++) {
    const di = iso(dd);
    const rs = d.rondas.filter(r => r.inicio <= di && r.fin >= di);
    const vs = d.vencen.filter(x => x.dia === di);
    celdas.push(`<div class="${di === hoyISO() ? 'hoy' : ''}"><span class="num">${dd}</span>
      ${rs.map(r => `<span class="ev ronda ${r.estado}" data-ronda="${r.id}" title="${esc(r.nombre)} · ${r.tipo === 'puntual' ? `puntual (${r.tags?.length || 0} tags) · ` : ''}${EST_RONDA[r.estado]}">${esc(r.central)} · ${esc(r.nombre)}</span>`).join('')}
      ${vs.map(x => `<a class="ev vence" href="#/tags?central=${esc(x.central)}&estado=por_vencer" title="Vencen ${x.n} tags de ${esc(x.central)}">⚠ ${esc(x.central)}: vencen ${x.n}</a>`).join('')}</div>`);
  }
  while (celdas.length % 7) celdas.push('<div class="fuera"></div>');
  const nom = primero.toLocaleDateString('es-CR', { month: 'long', year: 'numeric' });
  const mov = n => { const x = new Date(a, m - 1 + n, 1); return `${x.getFullYear()}-${String(x.getMonth() + 1).padStart(2, '0')}`; };
  // Plan anual: a inicio de año se fijan las dos rondas (semestres) de cada central. Se arma con las rondas que ya existen ese año.
  const anio = Number(prm.anio) || new Date().getFullYear();
  const centralesPlan = d.propuestas.map(p => p.central);
  // Cada columna es un semestre: la 1.ª ronda empieza entre enero y junio, la 2.ª entre julio y diciembre. Las rondas se ubican
  // por su fecha de inicio (no por el nombre), así una ronda nunca "desaparece" del plan ni se crea otra igual por error.
  const SEM = [[`${anio}-01-01`, `${anio}-06-30`], [`${anio}-07-01`, `${anio}-12-31`]];
  const semDe = f => f >= SEM[0][0] && f <= SEM[0][1] ? 0 : f >= SEM[1][0] && f <= SEM[1][1] ? 1 : -1;
  const plan = Object.fromEntries(centralesPlan.map(c => {
    const delAnio = todas.filter(r => r.central === c && r.inicio.startsWith(anio + '-')).sort((x, y) => x.inicio.localeCompare(y.inicio));
    const comp = r => r.tipo !== 'puntual';   // las columnas S1/S2 son las rondas completas del semestre
    const s = [delAnio.find(r => comp(r) && semDe(r.inicio) === 0), delAnio.find(r => comp(r) && semDe(r.inicio) === 1)];
    s.extra = delAnio.filter(r => !s.includes(r));   // rondas adicionales del año (p. ej. una ronda puntual creada con "Programar ronda")
    return [c, s];
  }));
  const celdaPlan = (c, i) => { const r = plan[c][i], [mn, mx] = SEM[i];
    return `<td><div class="plan-celda"><input type="date" min="${mn}" max="${mx}" data-plan="${esc(c)}|${i}|ini" value="${esc(r?.inicio || '')}" aria-label="${esc(c)} ronda ${i + 1}: inicio">
      <span class="tenue">→</span><input type="date" min="${mn}" data-plan="${esc(c)}|${i}|fin" value="${esc(r?.fin || '')}" aria-label="${esc(c)} ronda ${i + 1}: fin">
      ${r ? `${chip(r.estado, EST_RONDA[r.estado])}<button type="button" class="icono" data-ronda="${r.id}" title="Editar: técnicos, notas, cerrar o eliminar">✎</button>` : '<span class="chip">Nueva</span>'}</div>
      ${r && (r.tecnicos.length || r.notas) ? `<div class="sub">${r.tecnicos.length ? r.tecnicos.map(x => esc(tecnicos.find(u => u.cuenta === x)?.nombre || x)).join(', ') : ''}${r.tecnicos.length && r.notas ? ' · ' : ''}${esc(r.notas || '')}</div>` : ''}</td>`; };
  // Rondas adicionales del año (completas extra o puntuales), cada una editable, y el botón "+" para agregar otra.
  const extras = c => `<td><div class="plan-extras">${plan[c].extra.map(r => `<button type="button" class="ronda-extra" data-ronda="${r.id}" title="Editar la ronda">
      <b>${esc(r.nombre)}</b> <span class="sub">${fDia(r.inicio)} – ${fDia(r.fin)}</span>
      ${r.tipo === 'puntual' ? chip('info', `Puntual · ${r.tags.length} tag${r.tags.length === 1 ? '' : 's'}`) : chip('sin_prueba', 'Completa')} ${chip(r.estado, EST_RONDA[r.estado])}</button>`).join('')}
      <button type="button" class="agregar-ronda" data-agregar="${esc(c)}" title="Agregar otra ronda (completa o puntual)">+ Agregar ronda</button></div></td>`;
  v.innerHTML = `<div class="cabecera"><h2>Calendario de rondas</h2></div>
    <section class="tarjeta" id="secPlan">
      <div class="cabecera" style="margin-bottom:6px"><h3 style="margin:0">Plan del año</h3>
        <a href="#/calendario?anio=${anio - 1}"><button type="button">‹</button></a><b>${anio}</b><a href="#/calendario?anio=${anio + 1}"><button type="button">›</button></a>
        <span style="flex:1"></span><span class="sub" id="planEstado"></span><button class="primario" id="btnPlan">Guardar plan</button></div>
      <div class="tabla-env"><table><thead><tr><th>Central</th><th>1.ª ronda (${anio}-S1 · enero a junio)</th><th>2.ª ronda (${anio}-S2 · julio a diciembre)</th><th>Otras rondas ${anio}</th></tr></thead><tbody>
        ${d.propuestas.map(p => `<tr><td><b>${esc(p.central)}</b><div class="sub">${p.tags} tags${p.vencidos ? ` · <span style="color:var(--err)">${p.vencidos} vencidos</span>` : ''}${p.sin_prueba ? ` · ${p.sin_prueba} sin prueba` : ''}${p.primer_vencimiento ? ` · primer vencimiento ${fDia(p.primer_vencimiento)}` : ''}</div></td>
          ${celdaPlan(p.central, 0)}${celdaPlan(p.central, 1)}${extras(p.central)}</tr>`).join('')}
      </tbody></table></div></section>
    <section class="tarjeta">
      <div class="cabecera" style="margin-bottom:8px"><a href="#/calendario?mes=${mov(-1)}"><button>‹</button></a><h2 style="margin:0;text-transform:capitalize;flex:1;text-align:center">${esc(nom)}</h2><a href="#/calendario?mes=${mov(1)}"><button>›</button></a></div>
      <div class="cal">${['Lun', 'Mar', 'Mié', 'Jue', 'Vie', 'Sáb', 'Dom'].map(x => `<div class="dsem">${x}</div>`).join('')}${celdas.join('')}</div>
    </section>`;
  const editar = id => formRonda(todas.find(r => String(r.id) === String(id)), tecnicos);
  v.querySelectorAll('[data-ronda]').forEach(x => x.onclick = () => editar(x.dataset.ronda));
  // "+ Agregar ronda": nombre correlativo del año (CHAZ 2027-R3…), tipo puntual por defecto (las completas del semestre van en S1/S2).
  v.querySelectorAll('[data-agregar]').forEach(x => x.onclick = () => {
    const c = x.dataset.agregar, n = todas.filter(r => r.central === c && r.inicio.startsWith(anio + '-')).length + 1;
    const ini = anio === new Date().getFullYear() && hoyISO() > `${anio}-01-01` ? hoyISO() : `${anio}-01-15`;
    formRonda(null, tecnicos, { central: c, nombre: `${c} ${anio}-R${n}`, inicio: ini, tipo: 'puntual' });
  });
  // Plan anual: fin automático, aviso de cambios sin guardar y guardado de todas las filas de una vez.
  const ctl = (c, i, k) => v.querySelector(`[data-plan="${CSS.escape(`${c}|${i}|${k}`)}"]`);
  const marcar = () => { $('#planEstado').textContent = '● Cambios sin guardar'; $('#planEstado').style.color = 'var(--warn)'; };
  v.querySelectorAll('[data-plan$="|ini"]').forEach(x => x.onchange = () => {
    const [c, i] = x.dataset.plan.split('|');
    if (/^\d{4}-\d{2}-\d{2}$/.test(x.value)) ctl(c, i, 'fin').value = sumaDias(x.value, DIAS_RONDA);
    marcar();
  });
  v.querySelectorAll('[data-plan$="|fin"]').forEach(x => x.onchange = marcar);
  $('#btnPlan').onclick = async () => {
    const cambios = [], errores = [];
    for (const c of centralesPlan) for (const i of [0, 1]) {
      const r = plan[c][i], ini = ctl(c, i, 'ini').value, fin = ctl(c, i, 'fin').value;
      if (!ini && !fin) continue;
      if (!ini || !fin) { errores.push(`${c} ronda ${i + 1}: falta ${ini ? 'el fin' : 'el inicio'}`); continue; }
      if (fin < ini) { errores.push(`${c} ronda ${i + 1}: el fin es anterior al inicio`); continue; }
      if (semDe(ini) !== i) { errores.push(`${c} ronda ${i + 1}: debe empezar entre el ${fDia(SEM[i][0])} y el ${fDia(SEM[i][1])}`); continue; }
      if (r && r.inicio === ini && r.fin === fin) continue;
      cambios.push({ r, o: r ? { central: c, nombre: r.nombre, inicio: ini, fin, tecnicos: r.tecnicos, notas: r.notas, cerrada: !!r.cerrada }
        : { central: c, nombre: `${c} ${anio}-S${i + 1}`, inicio: ini, fin, tecnicos: [], notas: '' } });
    }
    if (errores.length) { toast(errores.join(' · '), true); return; }
    if (!cambios.length) { toast('No hay cambios que guardar.'); return; }
    const b = $('#btnPlan'); b.disabled = true;
    try {
      for (const { r, o } of cambios) r ? await api('api/rondas/' + r.id, { method: 'PUT', json: o }) : await api('api/rondas', { json: o });
      toast(`Plan ${anio} guardado: ${cambios.length} ronda${cambios.length > 1 ? 's' : ''}.`); navegar();
    } catch (e) { toast(e.message, true); b.disabled = false; }
  };
}
/* Ronda: completa (todos los tags de la central) o puntual (solo los tags elegidos: repetir rechazadas, sensores cambiados,
   tags que vencen antes…). Una ronda puntual cuenta su avance solo con sus tags, y en sus fechas solo esos tags están "en ronda". */
async function formRonda(r, tecnicos, nueva = {}) {
  const centrales = await api('api/centrales');
  const semestre = f => { const d = new Date((f || hoyISO()) + 'T12:00:00'); return `${d.getFullYear()}-S${d.getMonth() < 6 ? 1 : 2}`; };
  const ini = r?.inicio || nueva.inicio || hoyISO(), central = r?.central || nueva.central || centrales[0]?.central;
  const tipo = r?.tipo || nueva.tipo || 'completa', elegidos = new Set(r?.tags || []);
  const f = dialogo(r?.id ? 'Editar ronda' : 'Agregar ronda', `<div class="form">
      <label class="obligatorio">Central<select name="central" ${r?.id ? 'disabled' : ''}>${centrales.map(c => `<option ${c.central === central ? 'selected' : ''}>${esc(c.central)}</option>`).join('')}</select></label>
      <fieldset><legend>Unidades del paro (ninguna = toda la central)</legend><span id="rUnid"></span></fieldset>
      <label class="obligatorio">Nombre<input name="nombre" required maxlength="80" value="${esc(r?.nombre || nueva.nombre || `${central} ${semestre(ini)}`)}"></label>
      <label class="obligatorio">Inicio<input type="date" name="inicio" required value="${esc(ini)}"></label>
      <label class="obligatorio">Fin<input type="date" name="fin" required value="${esc(r?.fin || sumaDias(ini, DIAS_RONDA))}"></label>
      <fieldset class="ancho"><legend>Tipo de ronda</legend>
        <label class="check"><input type="radio" name="tipo" value="completa" ${tipo === 'completa' ? 'checked' : ''}> <b>Completa</b> · todos los tags de la central (las rondas semestrales)</label>
        <label class="check"><input type="radio" name="tipo" value="puntual" ${tipo === 'puntual' ? 'checked' : ''}> <b>Puntual</b> · solo los tags que elija (repetir pruebas, sensores cambiados, vencimientos)</label>
      </fieldset>
      <fieldset class="ancho" id="rTags" hidden><legend>Tags de la ronda puntual <span class="sub" id="rCuenta"></span></legend>
        <div class="fila" style="gap:6px;flex-wrap:wrap;margin-bottom:6px">
          <span class="sub">Marcar:</span><button type="button" data-sel="rechazadas">Rechazadas</button><button type="button" data-sel="vencen">Vencidos y por vencer</button>
          <button type="button" data-sel="sin_prueba">Sin prueba</button><button type="button" data-sel="ninguno">Ninguno</button>
          <input type="search" id="rBuscar" placeholder="Buscar tag" style="flex:1;min-width:140px"></div>
        <div class="lista-check" id="rLista"><span class="sub">Cargando tags…</span></div></fieldset>
      <fieldset><legend>Técnicos asignados (ninguno = todos)</legend>${tecnicos.map(u => `<label class="check"><input type="checkbox" name="tec" value="${esc(u.cuenta)}" ${r?.tecnicos?.includes(u.cuenta) ? 'checked' : ''}> ${esc(u.nombre)}</label>`).join('') || '<span class="sub">No hay técnicos habilitados.</span>'}</fieldset>
      <label class="ancho">Notas<textarea name="notas" maxlength="500">${esc(r?.notas || '')}</textarea></label>
      ${r?.id ? `<label class="check ancho"><input type="checkbox" name="cerrada" ${r.cerrada ? 'checked' : ''}> Ronda cerrada (terminada)</label>` : ''}</div>
      ${r?.id ? '<div class="acciones" style="justify-content:flex-start"><button type="button" class="peligro" id="btnBorrarRonda">Eliminar ronda</button></div>' : ''}`, {
    ancho: 'min(860px, 96vw)',
    alGuardar: async fd => {
      const t = fd.get('tipo') || 'completa';
      if (t === 'puntual' && !elegidos.size) throw new Error('Elija al menos un tag para la ronda puntual.');
      const o = { central: r?.central || fd.get('central'), nombre: fd.get('nombre'), inicio: fd.get('inicio'), fin: fd.get('fin'), tecnicos: fd.getAll('tec'), notas: fd.get('notas'),
        cerrada: fd.get('cerrada') === 'on', tipo: t, tags: t === 'puntual' ? [...elegidos] : [], unidad_gen: fd.getAll('ug').join(',') };
      r?.id ? await api('api/rondas/' + r.id, { method: 'PUT', json: o }) : await api('api/rondas', { json: o });
      toast('Ronda guardada.'); navegar();
    }
  });
  // Lista de tags de la central con atajos para marcar (se carga al elegir "Puntual" o al cambiar de central).
  let tags = [], rechazadas = new Set();
  const cuenta = () => { $('#rCuenta').textContent = `· ${elegidos.size} elegido${elegidos.size === 1 ? '' : 's'}`; };
  const pintar = () => {
    const q = $('#rBuscar').value.trim().toLowerCase();
    $('#rLista').innerHTML = tags.filter(t => !q || `${t.tag} ${t.descripcion}`.toLowerCase().includes(q)).map(t => `<label class="check"><input type="checkbox" data-tid="${esc(t.tid)}" ${elegidos.has(t.tid) ? 'checked' : ''}>
      <span class="mono">${esc(t.tag)}</span> <span class="sub">${esc(t.descripcion || '')}</span> ${chipCal(t.estado_cal)}${rechazadas.has(t.tid) ? ' ' + chip('rechazada', 'Rechazada') : ''}</label>`).join('') || '<span class="sub">Sin tags.</span>';
    cuenta();
    $('#rLista').querySelectorAll('[data-tid]').forEach(x => x.onchange = () => { x.checked ? elegidos.add(x.dataset.tid) : elegidos.delete(x.dataset.tid); cuenta(); });
  };
  const cargar = async () => {
    const c = r?.central || f.central.value;
    const [ts, ps] = await Promise.all([api('api/tags?' + new URLSearchParams({ central: c })), api('api/pruebas?' + new URLSearchParams({ central: c, simuladas: 'true', limite: 2000 }))]);
    tags = ts.filter(t => t.estado_cal !== 'no_aplica');
    // Rechazada = la prueba más reciente del tag fue rechazada por el ingeniero (hay que repetirla).
    const ult = new Map(); for (const p of ps) if (p.tid && !ult.has(p.tid)) ult.set(p.tid, p.estado);
    rechazadas = new Set([...ult].filter(([, e]) => e === 'rechazada').map(([t]) => t));
    pintar();
  };
  const verTipo = () => { const p = f.querySelector('[name=tipo]:checked')?.value === 'puntual'; $('#rTags').hidden = !p; if (p && !tags.length) cargar().catch(e => { $('#rLista').textContent = e.message; }); };
  f.querySelectorAll('[name=tipo]').forEach(x => x.onchange = verTipo); verTipo();
  $('#rBuscar').oninput = pintar;
  f.querySelectorAll('[data-sel]').forEach(b => b.onclick = () => {
    const s = b.dataset.sel;
    if (s === 'ninguno') elegidos.clear();
    for (const t of tags) if (s === 'rechazadas' ? rechazadas.has(t.tid) : s === 'vencen' ? ['vencido', 'por_vencer', 'requiere_recal'].includes(t.estado_cal) : s === 'sin_prueba' ? t.estado_cal === 'sin_prueba' : false) elegidos.add(t.tid);
    pintar();
  });
  // 14-12-2026: unidades del paro (una o varias); las casillas son las unidades de la central elegida.
  const marcadas = new Set(HistorialRondas.unidadesDe(r?.unidad_gen));
  const pintarUnidades = () => {
    const c = centrales.find(x => x.central === f.central.value), orden = u => u === 'COM' ? 900 : +u.slice(1) || 800;
    const us = [...new Set([...HistorialRondas.unidadesDe(c?.unidades || 'U1,U2,COM'), ...marcadas])].sort((a, b) => orden(a) - orden(b));
    $('#rUnid').innerHTML = us.map(u => `<label class="check" style="display:inline-flex;margin-right:16px"><input type="checkbox" name="ug" value="${esc(u)}" ${marcadas.has(u) ? 'checked' : ''}> ${esc(HistorialRondas.NOMBRE_U(u))}</label>`).join('');
    $('#rUnid').querySelectorAll('input').forEach(x => x.onchange = () => x.checked ? marcadas.add(x.value) : marcadas.delete(x.value));
  };
  pintarUnidades();
  if (!r?.id) f.central.onchange = () => { if (!nueva.nombre) f.nombre.value = `${f.central.value} ${semestre(f.inicio.value)}`; elegidos.clear(); tags = []; marcadas.clear(); pintarUnidades(); verTipo(); };
  // Una ronda suele durar dos días: al elegir el inicio, el fin se propone dos días después (se puede cambiar).
  f.inicio.oninput = f.inicio.onchange = () => { if (/^\d{4}-\d{2}-\d{2}$/.test(f.inicio.value)) f.fin.value = sumaDias(f.inicio.value, DIAS_RONDA); };
  const bb = f.querySelector('#btnBorrarRonda');
  if (bb) bb.onclick = async () => { if (!confirm('¿Eliminar la ronda?')) return; try { await api('api/rondas/' + r.id, { method: 'DELETE' }); $('#dlg').close(); toast('Ronda eliminada.'); navegar(); } catch (e) { $('#dlgErr').textContent = e.message; } };
}

/* ================= Equipo: patrones de referencia y calibraciones del pozo ================= */
// Misma pestaña que en la Estación: allí se hace la calibración; aquí el ingeniero ve los patrones, revisa y aprueba.
const CONF_POZO = { conforme: ['al_dia', 'Conforme'], no_conforme: ['vencido', 'No conforme'] };
async function equipo(v) {
  const [pats, cals] = await Promise.all([api('api/patrones'), api('api/calibraciones-pozo')]);
  const hoy = hoyISO();
  v.innerHTML = `<div class="cabecera"><h2>Equipo</h2><span class="sub">Pozo Fluke 9143 · patrones de referencia y calibraciones</span></div>
    <section class="tarjeta"><div class="cabecera"><h3 style="margin:0">Calibraciones del pozo</h3></div>
      <div class="sub" style="margin:4px 0 8px">Verificación y caracterización del bloque hecha en la Estación (Fluke 914X §7.5 y EURAMET cg-13). Vence al año de la calibración aprobada.</div>
      ${cals.length ? `<div class="tabla-env"><table><thead><tr><th>Fecha</th><th>Equipo</th><th>Técnico</th><th>Conformidad</th><th class="num">U máx. (k=2)</th><th>Vence</th><th>Estado</th></tr></thead><tbody>
        ${cals.map(c => `<tr class="clic" data-ir="#/calpozo/${c.id}"><td>${fFecha(c.inicio)}${c.simulada ? ' ' + chip('simulada', 'Simulada') : ''}</td><td class="mono">${esc(c.equipo_idn || c.equipo_serie || '')}</td>
          <td>${esc(c.tecnico_nombre || c.tecnico)}</td><td>${c.conformidad ? chip(...(CONF_POZO[c.conformidad] || ['', c.conformidad])) : '—'}</td>
          <td class="num">${c.u_max != null ? '±' + fNum(c.u_max, 3) + ' °C' : '—'}</td><td>${c.estado === 'aprobada' ? fDia(c.vence) : '—'}</td><td>${chip(c.estado, EST_PR[c.estado] || c.estado)}</td></tr>`).join('')}</tbody></table></div>`
        : '<div class="vacio">Todavía no hay calibraciones del pozo. Se hacen desde la Estación: Equipo → Calibración del pozo.</div>'}</section>
    <section class="tarjeta"><div class="cabecera"><h3 style="margin:0">Patrones de referencia (sondas)</h3><span style="flex:1"></span>${YO.tecnico ? '<button id="btnPatron">Registrar certificado</button>' : ''}</div>
      <div class="sub" style="margin:4px 0 8px">Cada certificado de calibración de una sonda se registra aparte (queda el historial). La calibración del pozo solo se acepta con el certificado vigente y los coeficientes del 9143 iguales a los del certificado.</div>
      ${pats.length ? `<div class="tabla-env"><table><thead><tr><th>Sonda</th><th>Serie</th><th>Certificado</th><th>Laboratorio</th><th>Calibrada</th><th>Vence</th><th class="num">U (k=2)</th><th>R0 · α · δ · β</th><th></th></tr></thead><tbody>
        ${pats.map(p => `<tr><td>${esc([p.fabricante, p.modelo].filter(Boolean).join(' ') || '—')}</td><td class="mono">${esc(p.serie)}</td><td>${esc(p.certificado)}</td><td>${esc(p.laboratorio)}</td>
          <td>${fDia(p.fecha_cal)}</td><td>${fDia(p.vence)} ${p.vence < hoy ? chip('vencido', 'Vencido') : chip('al_dia', 'Vigente')}</td><td class="num">±${fNum(p.u_k2, 3)}</td>
          <td class="mono" style="font-size:12px">${fNum(p.r0, 4)} · ${fNum(p.alfa, 8)} · ${fNum(p.delta, 5)} · ${fNum(p.beta, 5)}</td>
          <td>${YO.tecnico ? `<button data-patron="${p.id}">Editar</button>` : ''}</td></tr>`).join('')}</tbody></table></div>`
        : '<div class="vacio">Sin patrones registrados.</div>'}</section>`;
  clicFilas(v);
  const bp = $('#btnPatron'); if (bp) bp.onclick = () => formPatronServ(null);
  v.querySelectorAll('[data-patron]').forEach(b => b.onclick = () => formPatronServ(pats.find(p => String(p.id) === b.dataset.patron)));
}
function formPatronServ(p) {
  const val = (k, d = '') => esc(p?.[k] ?? d);
  dialogo(p ? 'Editar certificado del patrón' : 'Registrar certificado del patrón', `<div class="form">
      <label>Fabricante<input name="fabricante" maxlength="60" value="${val('fabricante', 'Fluke')}"></label>
      <label>Modelo<input name="modelo" maxlength="60" value="${val('modelo')}"></label>
      <label class="obligatorio">N.º de serie<input name="serie" required maxlength="60" value="${val('serie')}"></label>
      <label class="obligatorio">N.º de certificado<input name="certificado" required maxlength="80" value="${val('certificado')}"></label>
      <label class="obligatorio">Laboratorio<input name="laboratorio" required maxlength="120" value="${val('laboratorio')}"></label>
      <label class="obligatorio">Calibrada<input type="date" name="fecha_cal" required value="${val('fecha_cal')}"></label>
      <label class="obligatorio">Vence<input type="date" name="vence" required value="${val('vence')}"></label>
      <label class="obligatorio">U (k = 2), °C<input name="u_k2" required inputmode="decimal" value="${val('u_k2')}"></label>
      <label class="obligatorio">R0 (Ω)<input name="r0" required inputmode="decimal" value="${val('r0')}"></label>
      <label class="obligatorio">α<input name="alfa" required inputmode="decimal" value="${val('alfa')}"></label>
      <label class="obligatorio">δ<input name="delta" required inputmode="decimal" value="${val('delta')}"></label>
      <label class="obligatorio">β<input name="beta" required inputmode="decimal" value="${val('beta', '0')}"></label>
      <label class="ancho">Notas<textarea name="notas" maxlength="1000">${val('notas')}</textarea></label>
      ${p ? `<label class="check ancho"><input type="checkbox" name="activo" ${p.activo ? 'checked' : ''}> Activo (desmarque para ocultarlo si se registró por error)</label>` : ''}</div>`, {
    alGuardar: async fd => {
      const o = fdObj(fd);
      for (const k of ['u_k2', 'r0', 'alfa', 'delta', 'beta']) o[k] = o[k] === '' ? null : Number(String(o[k]).replace(',', '.'));
      o.conversion = 'CVD'; o.activo = p ? fd.get('activo') === 'on' : true;
      p ? await api('api/patrones/' + p.id, { method: 'PUT', json: o }) : await api('api/patrones', { json: o });
      toast('Certificado guardado.'); navegar();
    }
  });
}
async function calpozo(v, [id]) {
  const paq = await api('api/calibraciones-pozo/' + id);
  const c = paq.registro;
  const ex = { tecnico: c.tecnico_nombre || c.tecnico, estado: c.estado, revisor: c.revisor_nombre || c.revisor, revisada: c.revisada, observaciones_ingeniero: c.observaciones, hash: c.hash };
  tituloVista = `Calibración del pozo ${fDia(c.inicio)}`;
  const revisable = c.estado === 'recibida' || (c.estado === 'simulada' && YO.aprobar_simuladas && !c.revisada);
  v.innerHTML = `${migas('#/equipo', 'Equipo')}
    <div class="cabecera"><h2>Calibración del pozo · ${fFecha(c.inicio)}</h2>${chip(c.estado, EST_PR[c.estado] || c.estado)}
      <button class="primario" id="btnImprimir">Imprimir / Guardar PDF</button></div>
    <div class="informe-ct">${GestorCTInforme.htmlCalibracion(paq, ex)}</div>
    <section class="tarjeta" id="revision"><h3>Revisión del ingeniero</h3>${c.estado === 'aprobada' || c.estado === 'rechazada'
      ? `<div class="aviso ${c.estado === 'aprobada' ? 'ok' : 'err'}"><b>${EST_PR[c.estado]}</b> por ${esc(ex.revisor)} el ${fFecha(c.revisada)}.${c.observaciones ? `<div>${esc(c.observaciones)}</div>` : ''}</div>`
      : !YO.admin ? '<div class="sub">Pendiente de aprobación por un administrador.</div>'
      : !revisable ? '<div class="sub">Las calibraciones simuladas no se revisan.</div>'
      : `<form id="fRev"><label>Observaciones (obligatorias para rechazar)<textarea name="observaciones" maxlength="2000"></textarea></label>
        <div class="acciones"><button value="rechazar" class="peligro">Rechazar</button><button value="aprobar" class="ok">Aprobar</button></div></form>`}</section>`;
  $('#btnImprimir').onclick = () => GestorCTInforme.imprimirCalibracion(paq, ex);
  const fr = $('#fRev');
  if (fr) fr.onsubmit = async e => {
    e.preventDefault();
    const decision = e.submitter.value, obs = fr.observaciones.value.trim();
    if (decision === 'aprobar' && !confirm('¿Aprobar esta calibración del pozo? Una vez aprobada no se puede modificar.')) return;
    try { await api(`api/calibraciones-pozo/${id}/revisar`, { json: { decision, observaciones: obs } }); toast(decision === 'aprobar' ? 'Calibración aprobada.' : 'Calibración rechazada.'); navegar(); }
    catch (er) { toast(er.message, true); }
  };
}
// Tablero: aviso de la calibración de cada pozo (vigente, por vencer, vencida o por revisar).
function avisoPozos(pozos) {
  if (!pozos?.length) return '';
  const hoy = hoyISO(), en30 = new Date(Date.now() + 30 * 864e5).toISOString().slice(0, 10);
  return pozos.map(p => {
    const clase = !p.vence ? 'warn' : p.vence < hoy ? 'err' : p.vence <= en30 ? 'warn' : 'ok';
    const txt = !p.vence ? 'sin calibración aprobada' : p.vence < hoy ? `calibración VENCIDA desde el ${fDia(p.vence)}` : `calibración vigente hasta el ${fDia(p.vence)}`;
    return `<a class="aviso ${clase}" href="#/equipo" style="display:block;margin-bottom:8px;text-decoration:none">Pozo <b class="mono">${esc(p.equipo_idn || p.equipo_serie)}</b>: ${txt}${p.por_revisar ? ` · ${p.por_revisar} por revisar` : ''}</a>`;
  }).join('');
}

/* ================= Usuarios (admins) =================
   Desde el 25-11-2026 los perfiles se administran en TRAZA (Administración › Usuarios y permisos) y valen para todo el portal:
   Administrador → admin (aprueba pruebas), Técnico → tecnico. Aquí queda solo la consulta de quién usó el módulo. */
async function usuarios(v) {
  if (!YO.admin) { v.innerHTML = '<div class="aviso warn">Solo para administradores.</div>'; return; }
  const lista = await api('api/usuarios');
  v.innerHTML = `<div class="cabecera"><h2>Usuarios</h2><a href="/#/admin?s=usuarios" target="_top">Ir a Usuarios y permisos de TRAZA</a></div>
    <div class="aviso">Los usuarios y sus perfiles se administran en TRAZA: <b>Administración › Usuarios y permisos</b>. Un Administrador de TRAZA es administrador aquí (aprueba pruebas); un Técnico, técnico.</div>
    <section class="tarjeta tabla-env"><table><thead><tr><th>Nombre</th><th>Cuenta</th><th>Correo</th><th>Rol</th><th>Último ingreso</th></tr></thead><tbody>
    ${lista.map(u => `<tr><td>${esc(u.nombre)}</td><td class="mono">${esc(u.cuenta)}</td><td>${esc(u.correo || '')}</td>
      <td>${chip(u.rol === 'sin_acceso' ? 'no_aplica' : u.rol === 'tecnico' ? '' : 'info', ROL[u.rol])}</td><td>${u.ultima ? fFecha(u.ultima) : '<span class="tenue">Nunca entró</span>'}</td></tr>`).join('')}
    </tbody></table></section>`;
}

/* ================= Rondas: informe general (solo pruebas aprobadas) y archivo del servidor · admins ================= */
const urlArchivo = (ruta, descargar) => 'api/reportes/archivo?' + new URLSearchParams(descargar ? { ruta, descargar: 'true' } : { ruta });
const fTam = b => b >= 1048576 ? (b / 1048576).toFixed(1) + ' MB' : Math.max(1, Math.round(b / 1024)) + ' KB';
const avanceAprobado = r => {
  const t = r.tags_total || 0, a = r.tags_aprobados || 0;
  return `<div class="fila" title="${a} de ${t} tags con prueba aprobada"><div class="barra-avance" style="flex:1"><i style="width:${t ? 100 * a / t : 0}%"></i></div><span class="sub">${a}/${t}</span></div>`;
};
async function ronda(v, [id]) {
  const d = await api(`api/rondas/${id}/informe`);
  const r = d.ronda;
  tituloVista = `Ronda ${r.nombre}`;
  document.title = `Informe general de ronda ${r.nombre}`;   // si se imprime con Ctrl+P, el PDF propone este nombre
  const archivos = d.archivos || [];
  const general = archivos.find(a => a.ruta.endsWith('/Informe general de la ronda.html'));
  v.innerHTML = `${migas('#/rondas', 'Rondas')}
    <div class="cabecera no-imprimir"><h2>Informe general · ${esc(r.nombre)}</h2>${chip(r.estado, EST_RONDA[r.estado])}<span style="flex:1"></span>
      <button type="button" class="btn-informe" id="btnCorreo" title="Ventana de correo: con enlaces a SharePoint o con el PDF y el .zip adjuntos"><span aria-hidden="true">✉</span> Enviar por correo</button>
      ${d.sharepoint ? `<button type="button" class="btn-informe" id="btnSharePoint" title="Guarda (o actualiza) el informe general y el PDF y el Excel de cada prueba aprobada en SharePoint › DIPE › TRAZA"><span aria-hidden="true">☁</span> Guardar en SharePoint</button>` : ''}
      <button type="button" class="btn-informe" id="btnDescargar" title="Una carpeta (.zip) con el informe general y, por cada prueba aprobada, su PDF y su Excel"><span aria-hidden="true">⬇</span> Descargar todo (.zip)</button>
      <button type="button" class="primario" id="btnPdfGeneral" title="El informe general en PDF, con el nombre de la ronda">Descargar informe (PDF)</button></div>
    <div class="informe-ct">${GestorCTInformeRonda.html(d, { logo: 'comun/logo-coopelesca-electricidad.png', enlace: p => '#/prueba/' + p.id })}</div>
    <section class="tarjeta no-imprimir" style="margin-top:14px"><div class="cabecera-tarjeta"><h3>Archivos guardados en el servidor</h3><span class="sub mono">${esc(d.carpeta)}</span></div>
      <p class="sub">Cada prueba se guarda aquí al aprobarla (informe HTML + JSON original). ${r.estado === 'cerrada'
        ? (general ? 'El informe general se guardó al cerrar la ronda y se actualiza si se aprueba otra prueba.' : 'El informe general se guarda en unos segundos.')
        : 'El informe general se guarda al cerrar la ronda.'}</p>
      ${archivos.length ? `<table><thead><tr><th>Archivo</th><th>Tamaño</th><th>Guardado</th><th></th></tr></thead><tbody>${archivos.map(a => `<tr><td class="mono">${esc(a.ruta.split('/').pop())}</td>
        <td>${fTam(a.bytes)}</td><td>${fFecha(a.modificado)}</td><td>${/\.(html|pdf)$/.test(a.ruta) ? `<a href="${urlArchivo(a.ruta)}" target="_blank">Abrir</a> · ` : ''}<a href="${urlArchivo(a.ruta, true)}">Descargar</a></td></tr>`).join('')}</tbody></table>`
        : '<div class="vacio">Todavía no hay pruebas aprobadas de esta ronda.</div>'}</section>`;
  // Descargar: el servidor arma el PDF (o el .zip con todos los PDF) con Edge sin ventana: sale limpio, con colores y sin
  // el encabezado del navegador, y con el nombre de la ronda.
  const bajar = (ruta, defecto) => async ev => {
    const b = ev.currentTarget, txt = b.innerHTML;
    b.disabled = true; b.innerHTML = '<span aria-hidden="true">⏳</span> Preparando PDF…';
    try {
      const resp = await fetch(ruta);
      if (!resp.ok) { let m = ''; try { m = (await resp.json()).error; } catch { } throw new Error(m || 'Error ' + resp.status); }
      const cd = resp.headers.get('Content-Disposition') || '';
      const nombre = decodeURIComponent(cd.match(/filename\*=UTF-8''([^;]+)/)?.[1] || cd.match(/filename="?([^";]+)"?/)?.[1] || defecto);
      const url = URL.createObjectURL(await resp.blob());
      const a = document.createElement('a'); a.href = url; a.download = nombre; document.body.appendChild(a); a.click(); a.remove();
      setTimeout(() => URL.revokeObjectURL(url), 30000);
      toast(`Descargado: ${nombre}`);
    } catch (e) { toast(e.message, true); }
    finally { b.disabled = false; b.innerHTML = txt; }
  };
  $('#btnDescargar').onclick = bajar(`api/rondas/${r.id}/descargar`, 'ronda.zip');
  // Enviar por correo: ventana tipo Outlook (Para, CC, Asunto, adjuntos, barra de formato) con la VISTA PREVIA del correo tal
  // como llegará (plantilla del servidor) y el mensaje editable dentro. El servidor genera los archivos y envía con el
  // Outlook de esta PC en segundo plano, sin abrir ventanas, desde la cuenta del usuario.
  $('#btnCorreo').onclick = () => abrirCorreo(r);
  // SharePoint (02-12-2026): guarda los documentos de la ronda en DIPE › TRAZA (OneDrive los sube) y ofrece abrir la carpeta.
  if (d.sharepoint) $('#btnSharePoint').onclick = async ev => {
    const b = ev.currentTarget, txt = b.innerHTML;
    b.disabled = true; b.innerHTML = '<span aria-hidden="true">⏳</span> Guardando y subiendo…';
    try {
      const j = await api(`api/rondas/${r.id}/sharepoint`, { json: {} });
      if (!j.subido) { toast('Los documentos se guardaron, pero OneDrive todavía los está subiendo. Abra la carpeta en SharePoint en un momento (o vuelva a pulsar este botón).', true); return; }
      toast(j.archivos ? `Listo en SharePoint: ${j.archivos} archivo(s) nuevos o actualizados.` : 'SharePoint ya tenía todos los documentos al día.');
      window.open(j.carpeta, '_blank', 'noopener');
    } catch (e) { toast(e.message, true); }
    finally { b.disabled = false; b.innerHTML = txt; }
  };
  $('#btnPdfGeneral').onclick = bajar(`api/rondas/${r.id}/informe.pdf`, `Informe general de ronda ${r.nombre}.pdf`);
}
/* ---------- Ventana «Enviar informe por correo» (tipo Outlook) ---------- */
async function abrirCorreo(r) {
  let v;
  try { v = await api(`api/rondas/${r.id}/correo/vista`); } catch (e) { toast(e.message, true); return; }
  if (!v.local) { toast('«Enviar por correo» usa el Outlook de la PC donde corre TRAZA: solo funciona desde esa PC.', true); return; }
  const [nPdf, nZip] = v.adjuntos;
  // Para usa la «Información guardada» del navegador; CC NO (si los dos son de correo, el navegador rellena los dos a la vez):
  // CC sugiere las direcciones usadas antes en TRAZA (guardadas en este navegador).
  const RECIENTES = 'traza.correo.recientes';
  const recientes = (() => { try { return JSON.parse(localStorage.getItem(RECIENTES)) || []; } catch { return []; } })();
  const f = dialogo('Nuevo correo · Informe general de ronda', `
    <div class="correo">
      <div class="correo-campos">
        <div class="correo-fila"><span>Para</span><input name="para" type="text" autocomplete="email" placeholder="correo@coopelesca.co.cr; otro@coopelesca.co.cr"></div>
        <div class="correo-fila"><span>CC</span><input name="cc" type="text" autocomplete="off" list="correoRecientes" placeholder="(opcional)">
          <datalist id="correoRecientes">${recientes.map(x => `<option value="${esc(x)}">`).join('')}</datalist></div>
        <div class="correo-fila"><span>Asunto</span><input name="asunto" type="text" maxlength="250" value="${esc(v.asunto)}"></div>
        ${v.sharepoint ? `<div class="correo-fila correo-adjs"><span>Documentos</span><div>
          <label class="correo-ficha"><input type="radio" name="modo" value="enlaces" checked><b>🔗 Enlaces a SharePoint</b> <span class="sub">(recomendado: una sola copia en DIPE › TRAZA)</span></label>
          <label class="correo-ficha"><input type="radio" name="modo" value="adjuntos"><b>📎 Adjuntar archivos</b></label></div></div>` : ''}
        <div class="correo-fila correo-adjs" id="filaAdjuntos"${v.enlaces ? ' style="display:none"' : ''}><span>Adjuntos</span><div>
          <label class="correo-ficha"><input type="checkbox" name="pdf" checked><b>📄 ${esc(nPdf)}</b></label>
          <label class="correo-ficha"><input type="checkbox" name="zip" checked><b>🗂 ${esc(nZip)}</b></label></div></div>
      </div>
      <div class="correo-barra" role="toolbar" aria-label="Formato del mensaje">
        <button type="button" data-c="bold" title="Negrita (Ctrl+B)"><b>N</b></button>
        <button type="button" data-c="italic" title="Cursiva (Ctrl+I)"><i>K</i></button>
        <button type="button" data-c="underline" title="Subrayado (Ctrl+U)"><u>S</u></button>
        <span class="sep"></span>
        <button type="button" data-c="insertUnorderedList" title="Lista con viñetas">• Lista</button>
        <button type="button" data-c="insertOrderedList" title="Lista numerada">1. Lista</button>
        <span class="sep"></span>
        <button type="button" data-c="removeFormat" title="Quitar formato">Quitar formato</button>
        <span class="correo-nota">Escriba en el recuadro punteado; el resto del correo lo arma TRAZA.</span>
      </div>
      <div class="correo-hoja"></div>
      <p class="sub">Se envía desde su cuenta con Outlook, sin abrirlo, y queda en sus Elementos enviados. Separe varias direcciones con «;». Sin destinatarios puede abrirlo como borrador en Outlook.</p>
    </div>`, { ok: 'Enviar', ancho: 'min(860px, 96vw)', alGuardar: async fd => {
      const o = fdObj(fd);
      if (!o.para) throw new Error('Escriba al menos un destinatario en «Para».');
      if (!enlaces() && !fd.get('pdf') && !fd.get('zip')) throw new Error('Elija al menos un adjunto.');
      const b = f.querySelector('button[value="ok"]'); b.disabled = true; b.textContent = enlaces() ? 'Guardando en SharePoint y enviando…' : 'Enviando… (unos segundos)';
      try {
        const j = await api(`api/rondas/${r.id}/correo`, { json: { para: o.para, cc: o.cc, asunto: o.asunto, mensaje_html: editor.innerHTML, pdf: !!fd.get('pdf'), zip: !!fd.get('zip'), enlaces: enlaces() } });
        try { localStorage.setItem(RECIENTES, JSON.stringify([...new Set([...j.para, ...(j.cc || []), ...recientes].map(x => x.toLowerCase()))].slice(0, 25))); } catch { }
        toast((j.salio === false ?'Correo listo: quedó en la Bandeja de salida de Outlook y saldrá en cuanto Outlook se conecte.' : `Correo enviado a ${j.para.join(', ')}${j.cc?.length ? ' (CC ' + j.cc.join(', ') + ')' : ''}.`) + (j.subido === false ? ' Aviso: OneDrive todavía estaba subiendo los documentos; los enlaces funcionarán en cuanto termine.' : ''));
      } finally { b.disabled = false; b.textContent = 'Enviar'; }
    } });
  // El correo se dibuja entero (la plantilla tiene tablas abiertas antes del mensaje): el editor va en el lugar del mensaje.
  let editor;
  const pintar = (x, msg) => { f.querySelector('.correo-hoja').innerHTML = x.antes + '<div class="correo-editor" contenteditable="true" spellcheck="true" lang="es"></div>' + x.despues; editor = f.querySelector('.correo-editor'); editor.innerHTML = msg; };
  pintar(v, v.mensaje);
  const enlaces = () => !!f.querySelector('[name="modo"][value="enlaces"]')?.checked;
  // Al cambiar entre enlaces y adjuntos, o quitar/poner un adjunto, la vista previa se actualiza. El mensaje escrito se conserva;
  // si todavía es el mensaje por defecto, se cambia por el del otro modo («Se adjunta…» / «Se comparte… en SharePoint»).
  let modoAnt = v.enlaces ? 'enlaces' : 'adjuntos';
  const repintar = async () => {
    try {
      const modo = enlaces() ? 'enlaces' : 'adjuntos';
      f.querySelector('#filaAdjuntos').style.display = modo === 'enlaces' ? 'none' : '';
      const x = await api(`api/rondas/${r.id}/correo/vista?pdf=${f.pdf.checked}&zip=${f.zip.checked}&enlaces=${modo === 'enlaces'}`);
      const limpio = s => s.replace(/\s+/g, ' ').trim();
      const m = limpio(editor.innerHTML) === limpio(v.mensajes ? v.mensajes[modoAnt] : '') ? x.mensaje : editor.innerHTML;
      pintar(x, m); modoAnt = modo;
    } catch { }
  };
  f.querySelectorAll('[name="pdf"],[name="zip"],[name="modo"]').forEach(c => c.onchange = repintar);
  f.querySelectorAll('.correo-barra button[data-c]').forEach(btn => {
    btn.onmousedown = ev => ev.preventDefault();   // no quitar el foco ni la selección del editor
    btn.onclick = () => { editor.focus(); document.execCommand(btn.dataset.c, false, null); };
  });
  // Botón extra: abrir como borrador en Outlook (sin destinatarios).
  const acc = f.querySelector('.acciones');
  const bb = document.createElement('button'); bb.type = 'button'; bb.textContent = 'Abrir en Outlook'; bb.title = 'Abre este correo como borrador en Outlook, con los adjuntos';
  bb.onclick = async () => {
    bb.disabled = true; bb.textContent = 'Abriendo…';
    try { await api(`api/rondas/${r.id}/correo`, { json: { asunto: f.asunto.value, mensaje_html: editor.innerHTML, pdf: f.pdf.checked, zip: f.zip.checked, enlaces: enlaces() } }); $('#dlg').close(); toast('Borrador abierto en Outlook.'); }
    catch (e) { $('#dlgErr').textContent = e.message; } finally { bb.disabled = false; bb.textContent = 'Abrir en Outlook'; }
  };
  acc.insertBefore(bb, acc.firstChild);
  f.querySelector('[name="para"]').focus();
}
// La vista «Archivo del servidor» se quitó (24-11-2026): los archivos de cada ronda están en su informe general.
async function archivo() { location.replace('#/pruebas'); }

/* ================= Informe imprimible (PDF desde el navegador) ================= */
async function informe(v, _, prm) {
  if (prm.ronda) { location.hash = '#/ronda/' + prm.ronda; return; }   // el informe de una ronda es el general (solo aprobadas)
  const cab = (titulo, sub) => `<div class="inf-cab"><div><h1>${esc(titulo)}</h1><div class="sub">${sub}</div></div>
    <div style="text-align:right"><b>COOPELESCA R.L.</b><div class="sub">Generación · Unidad de Automatización</div><div class="sub">Emitido: ${fFecha(new Date().toISOString())}</div></div></div>`;
  const pie = `<div class="inf-pie">Gestor de Verificaciones de Temperatura (Gestor CT) · Tolerancias según IEC 60751 · Incertidumbre expandida con k = 2 (GUM, JCGM 100).
    Documento generado por el sistema; la aprobación del ingeniero queda registrada con usuario, fecha y huella de los datos.</div>`;
  const barra = `<div class="cabecera no-imprimir"><a href="javascript:history.back()">‹ Volver</a><span style="flex:1"></span><button class="primario" onclick="print()">Imprimir / Guardar PDF</button></div>`;
  if (prm.prueba) {   // el informe de una prueba es el común (mismo de la Estación)
    const d = await api('api/pruebas/' + prm.prueba + '?muestras=true');
    const pq = paqueteServidor(d), ex = extraServidor(d.prueba);
    v.innerHTML = `<div class="cabecera no-imprimir"><a href="javascript:history.back()">‹ Volver</a><span style="flex:1"></span><button class="primario" id="btnImprimir">Imprimir / Guardar PDF</button></div>
      <div class="informe-ct">${GestorCTInforme.html(pq, ex)}</div>`;
    $('#btnImprimir').onclick = () => GestorCTInforme.imprimir(pq, ex);
    return;
  }
  const central = prm.central;
  if (!central) { v.innerHTML = '<div class="aviso warn">Falta la central.</div>'; return; }
  const [lista, rondas, prs] = await Promise.all([api('api/tags?central=' + encodeURIComponent(central)), api('api/rondas?cerradas=true&central=' + encodeURIComponent(central)),
    api('api/pruebas?' + new URLSearchParams({ central, limite: 2000 }))]);
  const ronda = prm.ronda ? rondas.find(r => String(r.id) === prm.ronda) : null;
  const deRonda = ronda ? prs.filter(p => p.ronda_id === ronda.id) : null;
  const ult = {}; for (const p of (deRonda || prs)) if (p.tid && p.estado !== 'rechazada' && !ult[p.tid]) ult[p.tid] = p;
  const cuenta = k => lista.filter(t => t.estado_cal === k).length;
  v.innerHTML = `${barra}<div class="informe">${cab(`Informe de verificaciones · ${central}`, ronda ? `Ronda ${esc(ronda.nombre)} · ${fDia(ronda.inicio)} – ${fDia(ronda.fin)}` : 'Estado actual de todos los tags de temperatura')}
    <section class="kpis"><div class="kpi info"><b>${lista.length - cuenta('no_aplica')}</b><span>Tags a verificar</span></div><div class="kpi ok"><b>${cuenta('al_dia')}</b><span>Al día</span></div>
      <div class="kpi warn"><b>${cuenta('por_vencer')}</b><span>Por vencer</span></div><div class="kpi err"><b>${cuenta('vencido')}</b><span>Vencidos</span></div><div class="kpi"><b>${cuenta('sin_prueba')}</b><span>Sin prueba</span></div>
      ${ronda ? `<div class="kpi"><b>${ronda.tags_probados}/${ronda.tags_total}</b><span>Probados en la ronda</span></div>` : ''}</section>
    <section><table><thead><tr><th>Tag</th><th>Descripción</th><th>Sensor</th><th>${ronda ? 'Prueba en la ronda' : 'Última prueba'}</th><th>Resultado</th><th>Estado prueba</th><th>Vence</th><th>Estado</th></tr></thead><tbody>
      ${lista.map(t => { const p = ult[t.tid]; return `<tr><td class="mono">${esc(t.tag)}</td><td>${esc(t.descripcion || '')}</td><td>${t.sensor_id ? `${esc(t.sensor_modelo)}<div class="sub mono">${esc(t.sensor_serie)}</div>` : '—'}</td>
        <td>${p ? fDia(p.inicio) + `<div class="sub">${esc(tipoTxt(p))}</div>` : '—'}</td><td>${p ? chipRes(p.resultado) : ''}</td><td>${p ? chipPr(p) : ''}</td><td>${fDia(t.vence)}</td>
        <td>${chipCal(t.estado_cal)}${t.estado_cal === 'no_aplica' ? `<div class="sub">${esc(t.motivo_no_aplica)}</div>` : ''}</td></tr>`; }).join('')}
    </tbody></table></section>
    <section style="margin-top:28px" class="rejilla"><div>______________________________<div class="sub">Técnico</div></div><div>______________________________<div class="sub">Ingeniero a cargo · ${esc(YO.nombre)}</div></div></section>${pie}</div>`;
}

/* ---------- Arranque ---------- */
(async function () {
  try { YO = await api('api/yo'); }
  catch (e) { $('#vista').innerHTML = `<div class="aviso err">${esc(e.message)}</div>`; return; }
  $('#yo').innerHTML = `<span>${esc(YO.nombre)}</span>${chip(YO.admin ? 'info' : '', ROL[YO.rol])}${YO.desarrollo ? chip('simulada', 'Desarrollo') : ''}`;
  if (YO.rol === 'sin_acceso') {
    $('#menu').hidden = true;
    $('#vista').innerHTML = `<div class="aviso warn">Hola, ${esc(YO.nombre)}. Su cuenta (<b>${esc(YO.cuenta)}</b>) todavía no tiene acceso al Gestor CT. Su perfil se asigna en TRAZA (Administración › Usuarios y permisos): pídaselo a un administrador.</div>`;
    return;
  }
  document.querySelectorAll('[data-admin]').forEach(a => a.hidden = !YO.admin);
  api('api/sincronizacion').then(s => { $('#sincro').textContent = s.ok ? `Tags sincronizados con TRAZA · ${fFecha(s.ultima_ok)}` : s.mensaje; $('#sincro').style.color = s.ok ? '' : 'var(--err)'; }).catch(() => { });
  navegar();
})();

/* ---------- Visor de fotos: clic en una foto para verla grande (fotos de la ficha en los informes y en «Corregir prueba») ----------
   Igual que en la Estación: ← → (o las flechas de los lados) para pasar, «100 %» o clic en la foto para verla a tamaño real,
   Esc / ✕ / clic fuera para cerrar. No sale de la página (antes las fotos abrían otra pestaña). */
const visorFotos = { lista: [], i: 0 };
const vf = id => document.getElementById(id);
function abrirVisorFotos(lista, i = 0) {
  if (!lista.length) return;
  let dlg = vf('dlgFoto');
  if (!dlg) {
    dlg = document.createElement('dialog'); dlg.id = 'dlgFoto'; dlg.className = 'visor-foto';
    dlg.innerHTML = `<div class="vf-barra"><span id="vfTxt"></span><span class="crece"></span>
        <button type="button" id="vfZoom" title="Ver a tamaño real (también con clic en la foto)">100 %</button>
        <button type="button" id="vfCerrar" title="Cerrar (Esc)" aria-label="Cerrar">✕</button></div>
      <button type="button" class="vf-nav vf-ant" id="vfAnt" title="Foto anterior (←)" aria-label="Foto anterior">‹</button>
      <div class="vf-marco" id="vfMarco"><img id="vfImg" alt=""></div>
      <button type="button" class="vf-nav vf-sig" id="vfSig" title="Foto siguiente (→)" aria-label="Foto siguiente">›</button>`;
    document.body.append(dlg);
    const zoom = on => { vf('vfMarco').classList.toggle('real', on ?? !vf('vfMarco').classList.contains('real')); vf('vfZoom').textContent = vf('vfMarco').classList.contains('real') ? 'Ajustar' : '100 %'; };
    vf('vfZoom').onclick = () => zoom();
    vf('vfImg').onclick = ev => { ev.stopPropagation(); zoom(); };
    vf('vfCerrar').onclick = () => dlg.close();
    vf('vfAnt').onclick = () => mostrarFotoVisor(visorFotos.i - 1);
    vf('vfSig').onclick = () => mostrarFotoVisor(visorFotos.i + 1);
    vf('vfMarco').onclick = ev => { if (ev.target === vf('vfMarco')) dlg.close(); };   // clic fuera de la foto
    dlg.addEventListener('keydown', ev => {
      if (ev.key === 'ArrowLeft') { ev.preventDefault(); mostrarFotoVisor(visorFotos.i - 1); }
      if (ev.key === 'ArrowRight') { ev.preventDefault(); mostrarFotoVisor(visorFotos.i + 1); }
    });
    dlg.zoom = zoom;
  }
  visorFotos.lista = lista;
  dlg.zoom(false);
  mostrarFotoVisor(i);
  if (!dlg.open) dlg.showModal();
}
function mostrarFotoVisor(i) {
  const n = visorFotos.lista.length; if (!n) return;
  visorFotos.i = (i + n) % n;
  const f = visorFotos.lista[visorFotos.i];
  vf('vfImg').src = f.src; vf('vfImg').alt = f.alt || '';
  vf('vfTxt').textContent = `${f.alt || 'Foto'}${n > 1 ? ` · ${visorFotos.i + 1} de ${n}` : ''}`;
  vf('vfAnt').hidden = vf('vfSig').hidden = n < 2;
  vf('vfMarco').scrollTo(0, 0);
}
// Fotos de la ficha en un informe (.ict-fotos) o en «Corregir prueba» (.fotos-corr): se abren con las demás de su grupo.
document.addEventListener('click', ev => {
  const img = ev.target.closest?.('.ict-fotos img, .fotos-corr img'); if (!img || img.id === 'vfImg') return;
  ev.preventDefault(); ev.stopPropagation();   // las fotos guardadas venían en un enlace a otra pestaña
  const grupo = [...img.closest('.ict-fotos, .fotos-corr').querySelectorAll('img')];
  abrirVisorFotos(grupo.map(x => ({ src: x.currentSrc || x.src, alt: x.alt })), grupo.indexOf(img));
}, true);
