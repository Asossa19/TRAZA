/* Gestor CT · Gestor de Calibraciones de Temperatura · página del servidor central.
   Vistas: Inicio (tablero), Tags, Sensores, Pruebas, Calendario y Usuarios (admins), Informe imprimible. */
'use strict';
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

const EST_CAL = { al_dia: 'Al día', por_vencer: 'Por vencer', vencido: 'Vencido', sin_prueba: 'Sin prueba', no_aplica: 'No aplica' };
const EST_PR = { recibida: 'Por aprobar', aprobada: 'Aprobada', rechazada: 'Rechazada', simulada: 'Simulada' };
const EST_RONDA = { programada: 'Programada', en_curso: 'En curso', atrasada: 'Atrasada', cerrada: 'Cerrada' };
const TIPO = { multipunto: 'Multipunto', punto_unico: 'Punto único', histeresis: 'Histéresis' };
const MOMENTO = { as_found: 'As-found', as_left: 'As-left' };
const RES = { cumple: 'Cumple', no_cumple: 'No cumple', sin_veredicto: 'Sin veredicto' };
const ROL = { owner: 'Owner', admin: 'Administrador', tecnico: 'Técnico', sin_acceso: 'Sin acceso' };
const TIPO_SENSOR = { RTD: 'RTD (termorresistencia)', TERMOPAR: 'Termopar', TRANSMISOR: 'Transmisor con sensor', CARATULA: 'Termómetro de carátula' };
const chip = (clase, txt) => `<span class="chip ${esc(clase)}">${esc(txt)}</span>`;
const chipCal = e => chip(e, EST_CAL[e] || e);
const chipPr = p => chip(p.estado, EST_PR[p.estado] || p.estado);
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
const TOL = { AA: [0.10, 0.0017], A: [0.15, 0.002], B: [0.30, 0.005], C: [0.60, 0.01] };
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
const RUTAS = { '': inicio, tags, tag, sensores, sensor, pruebas, prueba, calendario, usuarios, informe, equipo, calpozo, rondas, ronda, archivo };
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
/* Botón para volver: muestra el nombre de la pantalla de la que se vino ("← Tags · CHAZ", "← Sensores"…) y regresa a ella
   con sus filtros. Si la ficha se abrió desde un enlace directo, lleva a la lista correspondiente. */
const TITULOS = { '': 'Inicio', tags: 'Tags', sensores: 'Sensores', pruebas: 'Pruebas', calendario: 'Calendario', usuarios: 'Usuarios', informe: 'Informe', equipo: 'Equipo', rondas: 'Rondas', archivo: 'Archivo del servidor' };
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
  const d = await api('/api/tablero');
  const t = d.totales;
  const filas = d.centrales.map(c => {
    const r = c.ronda;
    return `<tr class="clic" data-ir="#/tags?central=${esc(c.central)}">
      <td><b>${esc(c.central)}</b></td><td class="num">${c.total}</td><td class="num">${c.con_sensor}</td>
      <td class="num">${c.al_dia}</td><td class="num">${c.por_vencer || ''}</td><td class="num">${c.vencido || ''}</td><td class="num">${c.sin_prueba}</td>
      ${YO.admin ? `<td class="num">${c.pendientes_aprobacion || ''}</td>` : ''}
      <td>${r ? `${esc(r.nombre)} ${chip(r.estado, EST_RONDA[r.estado])}<div class="sub">${fDia(r.inicio)} – ${fDia(r.fin)}</div>` : '<span class="tenue">—</span>'}</td>
      <td style="min-width:140px">${r ? avance(r) : ''}</td>
      <td>${fDia(c.proximo_vencimiento)}</td>
      ${YO.admin ? `<td><a href="#/informe?central=${esc(c.central)}" onclick="event.stopPropagation()">Informe</a></td>` : ''}</tr>`;
  }).join('');
  const porAprobar = YO.admin ? `<section class="tarjeta"><h3>Pruebas por aprobar (${d.por_aprobar.length})</h3>${tablaPruebas(d.por_aprobar, true)}</section>` : '';
  const misRondas = d.mis_rondas.length ? d.mis_rondas.map(r => `<div class="tarjeta">
      <div class="fila"><b style="margin-right:auto">${esc(r.nombre)}</b>${r.tipo === 'puntual' ? chip('info', `Puntual · ${r.tags.length} tags`) + ' ' : ''}${chip(r.estado, EST_RONDA[r.estado])}</div>
      <div class="sub">${esc(r.central)} · ${fDia(r.inicio)} – ${fDia(r.fin)}</div>
      <div style="margin:8px 0">${avance(r)}</div>
      <a href="#/tags?central=${esc(r.central)}&ronda=${r.id}">Ver tags hechos y pendientes →</a></div>`).join('') : '<div class="vacio">No hay rondas abiertas.</div>';
  v.innerHTML = `
    <div class="cabecera"><h2>${YO.admin ? 'Tablero de calibraciones' : 'Mi trabajo'}</h2><span class="sub">Intervalo: ${YO.intervalo_dias} días · aviso ${YO.aviso_dias} días antes</span></div>
    <div class="kpis">
      <div class="kpi info"><b>${t.total}</b><span>Tags a calibrar</span></div>
      <div class="kpi ok"><b>${t.al_dia}</b><span>Al día</span></div>
      <div class="kpi warn"><b>${t.por_vencer}</b><span>Por vencer</span></div>
      <div class="kpi err"><b>${t.vencido}</b><span>Vencidos</span></div>
      <div class="kpi"><b>${t.sin_prueba}</b><span>Sin prueba aprobada</span></div>
      ${YO.admin ? `<div class="kpi warn"><b>${t.pendientes_aprobacion}</b><span>Por aprobar</span></div>` : ''}
    </div>
    ${avisoPozos(d.pozos)}
    <section><h3>Rondas abiertas</h3><div class="rejilla">${misRondas}</div></section>
    ${porAprobar}
    <section class="tarjeta"><h3>Por central</h3><div class="tabla-env"><table>
      <thead><tr><th>Central</th><th class="num">Tags</th><th class="num">Con sensor</th><th class="num">Al día</th><th class="num">Por vencer</th><th class="num">Vencidos</th>
      <th class="num">Sin prueba</th>${YO.admin ? '<th class="num">Por aprobar</th>' : ''}<th>Ronda</th><th>Avance</th><th>Próx. vencimiento</th>${YO.admin ? '<th></th>' : ''}</tr></thead>
      <tbody>${filas || '<tr><td colspan="12" class="vacio">Sin tags. ¿Ya se sincronizó con el Gestor de Tags?</td></tr>'}</tbody></table></div></section>
    ${d.mis_pruebas.length ? `<section class="tarjeta"><h3>Mis pruebas recientes</h3>${tablaPruebas(d.mis_pruebas)}</section>` : ''}`;
  clicFilas(v);
}
function clicFilas(v) { v.querySelectorAll('tr[data-ir]').forEach(tr => tr.onclick = () => location.hash = tr.dataset.ir); }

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
function proximaPrueba(t, rondas) {
  if (t.estado_cal === 'no_aplica') return null;
  const hoy = hoyISO(), ultima = t.ultima_prueba ? diaLocal(t.ultima_prueba) : null;
  return rondas.filter(r => r.central === t.central && (r.tipo !== 'puntual' || (r.tags || []).includes(t.tid)) && r.estado !== 'cerrada' && r.fin >= hoy && !(ultima && ultima >= r.inicio && ultima <= r.fin))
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
    api('/api/centrales'),
    api('/api/tags?' + new URLSearchParams({ central: prm.central || '', q: prm.q || '', estado: prm.estado || '' })),
    api('/api/rondas?cerradas=true')]);
  const ronda = prm.ronda ? rondas.find(r => String(r.id) === prm.ronda) : null;
  tituloVista = prm.central ? `Tags · ${prm.central}` : 'Tags';
  let estRonda = null;
  if (ronda) estRonda = estadosRonda(await api('/api/pruebas?' + new URLSearchParams({ central: ronda.central, simuladas: 'true', limite: 2000 })), ronda);
  const realizado = t => ['aprobada', 'por_aprobar'].includes(estRonda?.get(t.tid));
  // Ronda puntual: solo sus tags cuentan (los demás tags de la central no son parte de esa ronda).
  const enRonda = t => !ronda || ronda.tipo !== 'puntual' || (ronda.tags || []).includes(t.tid);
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
  if (bs) bs.onclick = async () => { bs.disabled = true; try { const r = await api('/api/tags/sincronizar', { method: 'POST' }); toast(r.mensaje, !r.ok); navegar(); } catch (e) { toast(e.message, true); } finally { bs.disabled = false; } };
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
  const [d, rondas, desc] = await Promise.all([api('/api/tags/' + encodeURIComponent(tid)), api('/api/rondas'), api('/api/descartes?tid=' + encodeURIComponent(tid)).catch(() => [])]);
  const t = d.tag; tituloVista = t.tag;
  const actual = d.instalaciones.find(i => !i.hasta);
  const prox = proximaPrueba(t, rondas);
  v.innerHTML = `
    ${migas(`#/tags?central=${encodeURIComponent(t.central)}`, `Tags · ${t.central}`)}
    <div class="cabecera"><h2 class="mono">${esc(t.tag)}</h2>${chipCal(t.estado_cal)}
      ${YO.admin ? `<button id="btnAlcance">${t.aplica ? 'Marcar como “no se calibra”' : 'Volver a incluir'}</button>` : ''}</div>
    <div class="rejilla">
      <section class="tarjeta"><h3>Tag</h3><dl class="kv">
        <dt>ID</dt><dd class="mono">${esc(t.tid)}</dd><dt>Central</dt><dd>${esc(t.central)}</dd>
        <dt>Descripción</dt><dd>${esc(t.descripcion || '—')}</dd><dt>Nombre propuesto</dt><dd class="mono">${esc(t.nombre_propuesto || '—')}</dd>
        <dt>Rango (Historian)</dt><dd>${fNum(t.min_eu, 0)} a ${fNum(t.max_eu, 0)} ${esc(t.unidad || '')}</dd>
        <dt>Última aprobada</dt><dd>${fDia(t.ultima_aprobada)}</dd><dt>Vence</dt><dd>${fDia(t.vence)}${t.dias_para_vencer != null ? ` (${t.dias_para_vencer < 0 ? 'hace ' + -t.dias_para_vencer : 'en ' + t.dias_para_vencer} días)` : ''}</dd>
        ${t.aplica ? `<dt>Próxima prueba</dt><dd>${prox ? `<b>${fDia(prox.inicio)}</b> · ronda ${esc(prox.nombre)} (${fDia(prox.inicio)} – ${fDia(prox.fin)})` : t.vence ? `Sin ronda programada · probar antes del ${fDia(t.vence)}` : 'Sin ronda programada'}</dd>`
          : `<dt>No se calibra</dt><dd>${esc(t.motivo_no_aplica)}</dd>`}
      </dl></section>
      <section class="tarjeta"><h3>Sensor instalado</h3>${actual ? `<dl class="kv">
          <dt>Sensor</dt><dd><a href="#/sensor/${actual.sensor_id}">${esc(actual.fabricante)} ${esc(actual.modelo)}</a></dd>
          <dt>Serie</dt><dd class="mono">${esc(actual.serie)}</dd><dt>Tipo</dt><dd>${esc(TIPO_SENSOR[actual.tipo] || actual.tipo)} ${esc(actual.elemento || '')} ${actual.clase ? '· clase ' + esc(actual.clase) : ''}</dd>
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
        <td>${esc(i.fabricante)} ${esc(i.modelo)}</td><td class="mono">${esc(i.serie)}</td><td>${esc(i.motivo || '')}${i.motivo_retiro ? `<div class="sub">Retiro: ${esc(i.motivo_retiro)}</div>` : ''}</td><td>${esc(i.por_nombre || i.por)}</td></tr>`).join('')}
      </tbody></table></div>` : '<div class="vacio">Sin registros.</div>'}</section>`;
  clicFilas(v);
  // Gráficas de la última prueba (la más reciente, cualquiera sea su estado), con el mismo dibujo del informe.
  if (d.pruebas.length) api('/api/pruebas/' + d.pruebas[0].id + '?muestras=true')
    .then(u => { const c = $('#ultimaPrueba'); if (c) c.innerHTML = GestorCTInforme.compacto(paqueteServidor(u), extraServidor(u.prueba)); })
    .catch(e => { const c = $('#ultimaPrueba'); if (c) c.innerHTML = `<div class="vacio">No se pudo cargar la prueba: ${esc(e.message)}</div>`; });
  const ba = $('#btnAlcance');
  if (ba) ba.onclick = () => t.aplica
    ? dialogo('Este tag no se calibra', `<p class="sub">Queda fuera del conteo de la ronda y del tablero. Ejemplo: RTD de estator embebido, no extraíble.</p>
        <label class="obligatorio">Motivo<input name="motivo" required minlength="3" maxlength="200"></label>`,
        { alGuardar: async fd => { await api(`/api/tags/${tid}/alcance`, { method: 'PUT', json: { aplica: false, motivo: fd.get('motivo') } }); navegar(); } })
    : api(`/api/tags/${tid}/alcance`, { method: 'PUT', json: { aplica: true } }).then(navegar).catch(e => toast(e.message, true));
  const bi = $('#btnInstalar'); if (bi) bi.onclick = () => elegirSensor(t);
  const br = $('#btnRetirar');
  if (br) br.onclick = () => dialogo('Retirar el sensor del tag', `<p class="sub">El sensor ${esc(actual.serie)} queda libre (sin tag). Su historial se conserva.</p>
      <label class="obligatorio">Motivo<input name="motivo" required minlength="3" maxlength="200" placeholder="Dañado, enviado a reparación…"></label>`,
    { ok: 'Retirar', alGuardar: async fd => { await api(`/api/instalaciones/${actual.id}/retirar`, { json: { motivo: fd.get('motivo') } }); navegar(); } });
}

async function elegirSensor(t) {
  const libres = await api('/api/sensores?libres=true');
  dialogo(`Sensor para ${t.tag}`, `
    <p class="sub">Elija un sensor ya registrado que esté libre, o registre uno nuevo con sus datos físicos.</p>
    <label>Sensor libre<select name="sensor"><option value="">— Registrar uno nuevo —</option>
      ${libres.map(s => `<option value="${s.id}">${esc(s.fabricante)} ${esc(s.modelo)} · ${esc(s.serie)}</option>`).join('')}</select></label>
    <label>Motivo del cambio<input name="motivo" maxlength="200" placeholder="Alta inicial, reemplazo por falla…"></label>`, {
    ok: 'Continuar', alGuardar: async fd => {
      const sid = fd.get('sensor'), motivo = fd.get('motivo');
      if (sid) { await api('/api/instalaciones', { json: { tid: t.tid, sensor_id: Number(sid), motivo } }); toast('Sensor instalado.'); navegar(); return; }
      $('#dlg').close();
      formSensor(null, async s => { await api('/api/instalaciones', { json: { tid: t.tid, sensor_id: s.id, motivo } }); toast('Sensor registrado e instalado.'); navegar(); });
      return false;
    }
  });
}

/* ================= Sensores ================= */
const CAMPOS_SENSOR = [
  ['Identificación', [['tipo', 'Tipo', 'sel', true], ['elemento', 'Elemento (Pt100, K…)'], ['fabricante', 'Fabricante', 't', true], ['modelo', 'Modelo', 't', true], ['serie', 'N.º de serie', 't', true]]],
  ['Eléctrico (RTD)', [['r0', 'R0 (Ω)', 'r0', true], ['hilos', 'Hilos', 'hilos', true], ['clase', 'Clase IEC 60751', 'clase', true], ['r_cable_ohm', 'R de cable (Ω)', 'n'], ['cable_m', 'Largo del cable (m)', 'n']]],
  ['Dimensiones', [['diametro_mm', 'Diámetro de vaina (mm)', 'n'], ['longitud_mm', 'Longitud total (mm)', 'n'], ['insercion_mm', 'Long. de inserción en la funda (mm)', 'n'], ['material_vaina', 'Material de la vaina/funda'], ['cabezal', 'Cabezal / conexión']]],
  ['Operación', [['rango_min', 'Rango mín. (°C)', 'n'], ['rango_max', 'Rango máx. (°C)', 'n']]]];
function campoSensor([k, et, tipo = 't', req], s) {
  const val = s?.[k] ?? '';
  const sel = (ops) => `<select name="${k}" ${req ? 'required' : ''}><option value=""></option>${ops.map(([v, t]) => `<option value="${v}" ${String(val) === String(v) ? 'selected' : ''}>${t}</option>`).join('')}</select>`;
  const ctl = tipo === 'sel' ? sel(Object.entries(TIPO_SENSOR)) : tipo === 'r0' ? sel([[100, '100 Ω (Pt100)'], [1000, '1000 Ω (Pt1000)']])
    : tipo === 'hilos' ? sel([[2, '2 hilos'], [3, '3 hilos'], [4, '4 hilos']]) : tipo === 'clase' ? sel([['AA', 'AA'], ['A', 'A'], ['B', 'B'], ['C', 'C']])
    : `<input name="${k}" ${tipo === 'n' ? 'inputmode="decimal"' : ''} value="${esc(val)}" ${req ? 'required' : ''} maxlength="80">`;
  return `<label class="${req ? 'obligatorio' : ''}" data-campo="${k}">${et}${ctl}</label>`;
}
function formSensor(s, despues) {
  const f = dialogo(s ? 'Editar sensor' : 'Nuevo sensor', `<div class="form">
    ${CAMPOS_SENSOR.map(([g, cs]) => `<fieldset data-grupo="${g}"><legend>${g}</legend>${cs.map(c => campoSensor(c, s)).join('')}</fieldset>`).join('')}
    <label class="ancho">Notas<textarea name="notas" maxlength="1000">${esc(s?.notas || '')}</textarea></label></div>`, {
    ancho: 'min(900px, 96vw)', alGuardar: async fd => {
      const o = fdObj(fd);
      for (const k of ['r0', 'hilos', 'r_cable_ohm', 'cable_m', 'diametro_mm', 'longitud_mm', 'insercion_mm', 'rango_min', 'rango_max']) o[k] = numO(o[k]);
      const r = s ? await api('/api/sensores/' + s.id, { method: 'PUT', json: o }) : await api('/api/sensores', { json: o });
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
  const lista = await api('/api/sensores?' + new URLSearchParams({ q: prm.q || '' }));
  const porTipo = prm.vista !== 'todos';
  const filaSensor = s => `<tr class="clic" data-ir="#/sensor/${s.id}"><td>${esc(s.fabricante)} ${esc(s.modelo)}</td><td class="mono">${esc(s.serie)}</td><td>${esc(s.elemento || s.tipo)}${s.hilos ? ` · ${s.hilos} hilos` : ''}</td>
      <td>${esc(s.clase || '—')}</td><td>${s.tid ? `<span class="mono">${esc(s.tag)}</span><div class="sub">${esc(s.central)}</div>` : chip('sin_prueba', 'Libre')}</td><td>${fFecha(s.modificado)}</td></tr>`;
  // Por tipo: fabricante + modelo + elemento + hilos + clase. Cada tipo se despliega para ver sus sensores.
  const grupos = [...lista.reduce((m, s) => { const k = [s.fabricante, s.modelo, s.elemento || s.tipo, s.hilos, s.clase].join('|'); (m.get(k) || m.set(k, []).get(k)).push(s); return m; }, new Map()).values()]
    .sort((a, b) => b.length - a.length || `${a[0].fabricante} ${a[0].modelo}`.localeCompare(`${b[0].fabricante} ${b[0].modelo}`));
  const tablaTipos = grupos.map((g, i) => {
    const s0 = g[0], inst = g.filter(s => s.tid), centrales = [...new Set(inst.map(s => s.central))].sort();
    return `<tr class="clic grupo" data-grupo="${i}"><td><span class="flecha-grupo">▸</span> <b>${esc(s0.fabricante)} ${esc(s0.modelo)}</b></td>
        <td>${esc(s0.elemento || TIPO_SENSOR[s0.tipo] || s0.tipo)}${s0.hilos ? ` · ${s0.hilos} hilos` : ''}</td><td>${esc(s0.clase || '—')}</td>
        <td class="num"><b>${g.length}</b></td><td class="num">${inst.length}</td><td class="num">${g.length - inst.length || ''}</td><td class="sub">${centrales.map(esc).join(', ') || '—'}</td></tr>
      <tr class="detalle-grupo" data-detalle="${i}" hidden><td colspan="7"><table><thead><tr><th>Serie</th><th>Instalado en</th><th>Central</th><th>Modificado</th></tr></thead>
        <tbody>${g.map(s => `<tr class="clic" data-ir="#/sensor/${s.id}"><td class="mono">${esc(s.serie)}</td>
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
  const d = await api('/api/sensores/' + id);
  const s = d.sensor;
  const dd = (k, t, u = '') => s[k] != null && s[k] !== '' ? `<dt>${t}</dt><dd>${esc(s[k])}${u}</dd>` : '';
  tituloVista = `Sensor ${s.serie}`;
  v.innerHTML = `${migas('#/sensores', 'Sensores')}
    <div class="cabecera"><h2>${esc(s.fabricante)} ${esc(s.modelo)} · <span class="mono">${esc(s.serie)}</span></h2>${YO.tecnico ? '<button id="btnEditar">Editar datos</button>' : ''}</div>
    <div class="rejilla">
      <section class="tarjeta"><h3>Datos del sensor</h3><dl class="kv">
        <dt>Tipo</dt><dd>${esc(TIPO_SENSOR[s.tipo] || s.tipo)}</dd>${dd('elemento', 'Elemento')}${dd('r0', 'R0', ' Ω')}${dd('hilos', 'Hilos')}${dd('clase', 'Clase IEC 60751')}
        ${dd('r_cable_ohm', 'R de cable', ' Ω')}${dd('cable_m', 'Largo del cable', ' m')}${dd('diametro_mm', 'Diámetro de vaina', ' mm')}${dd('longitud_mm', 'Longitud total', ' mm')}
        ${dd('insercion_mm', 'Inserción en la funda', ' mm')}${dd('material_vaina', 'Material vaina/funda')}${dd('cabezal', 'Cabezal')}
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

/* ================= Pruebas (por año y por rondas) =================
   La pestaña Pruebas agrupa por año (carpeta desplegable) y, dentro, por ronda; cada ronda se despliega con sus pruebas. «Sin ronda» por año.
   La lista plana con filtros sigue en #/pruebas?vista=lista (y con ?estado= o ?ronda_id=). Las rondas desplegadas quedan en
   la dirección (?abiertas=), así al volver de una prueba siguen abiertas. */
async function pruebas(v, _, prm) {
  if (prm.vista === 'lista' || prm.estado || prm.ronda_id) return pruebasLista(v, _, prm);
  const [todas, centrales, sinRondaT] = await Promise.all([api('/api/rondas?cerradas=true'), api('/api/centrales'), api('/api/pruebas?ronda_id=0&simuladas=true&limite=2000')]);
  // Año de una ronda: el de su fecha de inicio (una ronda creada en el Calendario para 2027 aparece sola en la carpeta 2027).
  const rondas = todas.filter(r => (!prm.central || r.central === prm.central) && (!prm.er || r.estado === prm.er))
    .sort((a, b) => b.inicio.localeCompare(a.inicio) || a.central.localeCompare(b.central));
  const sinRonda = sinRondaT.filter(p => !prm.central || p.central === prm.central);
  const anioP = p => String(new Date(p.inicio).getFullYear());
  const anios = [...new Set([...rondas.map(r => r.inicio.slice(0, 4)), ...(prm.er ? [] : sinRonda.map(anioP))])].sort().reverse();
  // Qué está abierto: en la dirección (?anios=…&abiertas=…) para volver igual desde una prueba. Por defecto, el año actual.
  const hoyA = String(new Date().getFullYear());
  const aniosAb = new Set(prm.anios !== undefined ? prm.anios.split(',').filter(Boolean) : [anios.includes(hoyA) ? hoyA : anios[0]].filter(Boolean));
  const abiertas = new Set((prm.abiertas || '').split(',').filter(Boolean));
  const col = YO.admin ? 8 : 7;
  const porAprobar = ps => ps.filter(p => p.estado === 'recibida' || (YO.aprobar_simuladas && p.estado === 'simulada')).length;
  const pruebasTxt = (n, pend) => `<b>${n}</b>${pend ? ` ${chip('recibida', pend + ' por aprobar')}` : ''}`;
  const fila = (clave, anio, celdas) => `<tr class="clic grupo" data-grupo="${clave}" data-anio="${anio}" ${aniosAb.has(anio) ? '' : 'hidden'}>
      <td style="padding-left:22px"><span class="flecha-grupo">${abiertas.has(clave) ? '▾' : '▸'}</span></td>${celdas}</tr>
    <tr class="detalle-grupo" data-detalle="${clave}" data-anio="${anio}" ${aniosAb.has(anio) && abiertas.has(clave) ? '' : 'hidden'}><td colspan="${col}"><div class="vacio">Cargando…</div></td></tr>`;
  const bloqueAnio = a => {
    const rs = rondas.filter(r => r.inicio.startsWith(a)), sr = prm.er ? [] : sinRonda.filter(p => anioP(p) === a);
    const n = rs.reduce((s, r) => s + r.n_pruebas, 0) + sr.length, pend = rs.reduce((s, r) => s + r.n_por_aprobar, 0) + porAprobar(sr);
    const aprob = rs.reduce((s, r) => s + r.n_aprobadas, 0) + sr.filter(p => p.estado === 'aprobada').length;
    return `<tr class="clic anio" data-anio-grupo="${a}"><td><span class="flecha-grupo">${aniosAb.has(a) ? '▾' : '▸'}</span></td>
        <td colspan="${col - 1}"><b style="font-size:15px">📁 ${a}</b> <span class="sub">· ${rs.length} ronda${rs.length === 1 ? '' : 's'} · ${n} prueba${n === 1 ? '' : 's'}${aprob ? ` · ${aprob} aprobada${aprob === 1 ? '' : 's'}` : ''}</span>${pend ? ' ' + chip('recibida', pend + ' por aprobar') : ''}</td></tr>
      ${rs.map(r => fila(String(r.id), a, `<td><b>${esc(r.nombre)}</b><div class="sub">${r.tipo === 'puntual' ? `Puntual · ${r.tags.length} tags` : 'Completa'}</div></td>
        <td>${esc(r.central)}</td><td>${fDia(r.inicio)} – ${fDia(r.fin)}</td><td>${chip(r.estado, EST_RONDA[r.estado])}</td><td>${pruebasTxt(r.n_pruebas, r.n_por_aprobar)}</td>
        <td style="min-width:150px">${avanceAprobado(r)}</td>${YO.admin ? `<td><a href="#/ronda/${r.id}" onclick="event.stopPropagation()">Informe general</a></td>` : ''}`)).join('')}
      ${sr.length ? fila('sin' + a, a, `<td><b>Sin ronda</b><div class="sub">Fuera de ronda y pruebas libres de ${a}</div></td><td>${esc(prm.central || '—')}</td><td>—</td><td></td>
        <td>${pruebasTxt(sr.length, porAprobar(sr))}</td><td></td>${YO.admin ? '<td></td>' : ''}`) : ''}
      ${rs.length || sr.length ? '' : `<tr data-anio="${a}" ${aniosAb.has(a) ? '' : 'hidden'}><td colspan="${col}" class="vacio">Sin rondas.</td></tr>`}`;
  };
  v.innerHTML = `<div class="cabecera"><h2>Pruebas</h2><span style="flex:1"></span><a class="boton" href="#/pruebas?vista=lista">Ver como lista</a>
      ${YO.admin ? '<a class="boton" href="#/archivo">Archivo del servidor</a>' : ''}</div>
    <form class="filtros tarjeta" id="fR">
      <label>Central<select name="central"><option value="">Todas</option>${centrales.map(c => `<option ${c.central === prm.central ? 'selected' : ''}>${esc(c.central)}</option>`).join('')}</select></label>
      <label>Estado de la ronda<select name="er"><option value="">Todos</option>${Object.entries(EST_RONDA).map(([k, t]) => `<option value="${k}" ${k === prm.er ? 'selected' : ''}>${t}</option>`).join('')}</select></label>
      <span class="sub">${rondas.length} rondas en ${anios.length} año${anios.length === 1 ? '' : 's'} · clic en un año para ver sus rondas, y en una ronda para ver sus pruebas</span></form>
    <section class="tarjeta tabla-env"><table><thead><tr><th></th><th>Ronda</th><th>Central</th><th>Fechas</th><th>Estado</th><th>Pruebas</th><th>Tags con prueba aprobada</th>${YO.admin ? '<th></th>' : ''}</tr></thead><tbody>
      ${anios.map(bloqueAnio).join('') || `<tr><td colspan="${col}" class="vacio">No hay rondas con ese filtro.</td></tr>`}
    </tbody></table></section>`;
  $('#fR').onchange = e => location.hash = '#/pruebas?' + new URLSearchParams([...new FormData(e.currentTarget)].filter(([, x]) => x));
  const recordar = () => {   // sin recargar: solo la dirección, para volver a encontrarlo igual
    const q = new URLSearchParams(Object.entries({ ...prm, anios: [...aniosAb].join(','), abiertas: [...abiertas].join(',') }).filter(([k, x]) => x || k === 'anios'));
    history.replaceState(null, '', '#/pruebas?' + q);
    if (pila.length) pila[pila.length - 1].hash = location.hash;
  };
  const cargadas = new Set();
  async function abrir(clave) {
    const d = v.querySelector(`[data-detalle="${clave}"] > td`);
    if (!d || cargadas.has(clave)) return; cargadas.add(clave);
    try {
      const sin = clave.startsWith('sin');
      const ps = sin ? sinRonda.filter(p => anioP(p) === clave.slice(3)) : await api(`/api/pruebas?ronda_id=${clave}&simuladas=true&limite=2000`);
      d.innerHTML = ps.length ? tablaPruebas(ps, sin) : '<div class="vacio">Esta ronda todavía no tiene pruebas.</div>';
      clicFilas(d);
    } catch (e) { d.innerHTML = `<div class="aviso err">${esc(e.message)}</div>`; cargadas.delete(clave); }
  }
  v.querySelectorAll('tr.anio').forEach(tr => tr.onclick = () => {
    const a = tr.dataset.anioGrupo, abrirA = !aniosAb.has(a);
    if (abrirA) aniosAb.add(a); else aniosAb.delete(a);
    tr.querySelector('.flecha-grupo').textContent = abrirA ? '▾' : '▸';
    v.querySelectorAll(`tr[data-anio="${a}"]`).forEach(x => { x.hidden = !abrirA || (x.classList.contains('detalle-grupo') && !abiertas.has(x.dataset.detalle)); });
    if (abrirA) [...abiertas].forEach(abrir);
    recordar();
  });
  v.querySelectorAll('tr.grupo').forEach(tr => tr.onclick = () => {
    const k = tr.dataset.grupo, d = v.querySelector(`[data-detalle="${k}"]`);
    d.hidden = !d.hidden; tr.querySelector('.flecha-grupo').textContent = d.hidden ? '▸' : '▾';
    if (d.hidden) abiertas.delete(k); else { abiertas.add(k); abrir(k); }
    recordar();
  });
  [...abiertas].filter(k => !v.querySelector(`[data-detalle="${k}"]`)?.hidden).forEach(abrir);
}
/* Lista plana de pruebas con filtros (estado, central, ronda). */
async function pruebasLista(v, _, prm) {
  // Las simuladas se muestran (con su etiqueta) salvo que se marque "Ocultar simuladas". Solo se mandan los filtros con valor.
  const ocultar = !!prm.ocultar_sim && prm.estado !== 'simulada';
  // Ronda: una ronda en particular, o "0" = pruebas que no cayeron en ninguna ronda (fuera de ronda o libres).
  const filtros = Object.entries({ estado: prm.estado, central: prm.central, ronda_id: prm.ronda_id, simuladas: ocultar ? '' : 'true', limite: 2000 }).filter(([, x]) => x);
  const [lista, centrales, rondasT] = await Promise.all([api('/api/pruebas?' + new URLSearchParams(filtros)), api('/api/centrales'),
    api('/api/rondas?cerradas=true' + (prm.central ? '&central=' + encodeURIComponent(prm.central) : ''))]);
  rondasT.sort((a, b) => b.inicio.localeCompare(a.inicio) || a.central.localeCompare(b.central));
  v.innerHTML = `<div class="cabecera"><h2>Pruebas · lista</h2><span style="flex:1"></span><a class="boton" href="#/pruebas">Ver por rondas</a></div>
    <form class="filtros tarjeta" id="fP"><input type="hidden" name="vista" value="lista">
      <label>Estado<select name="estado"><option value="">Todos</option>${Object.entries(EST_PR).map(([k, t]) => `<option value="${k}" ${k === prm.estado ? 'selected' : ''}>${t}</option>`).join('')}</select></label>
      <label>Central<select name="central"><option value="">Todas</option>${centrales.map(c => `<option ${c.central === prm.central ? 'selected' : ''}>${esc(c.central)}</option>`).join('')}</select></label>
      <label>Ronda<select name="ronda_id"><option value="">Todas</option><option value="0" ${prm.ronda_id === '0' ? 'selected' : ''}>Sin ronda (fuera de ronda o libres)</option>
        ${rondasT.map(r => `<option value="${r.id}" ${String(r.id) === prm.ronda_id ? 'selected' : ''}>${prm.central ? '' : esc(r.central) + ' · '}${esc(r.nombre)}${r.estado === 'cerrada' ? ' (cerrada)' : ''}</option>`).join('')}</select></label>
      <label class="check"><input type="checkbox" name="ocultar_sim" value="1" ${ocultar ? 'checked' : ''}> Ocultar simuladas</label>
      <span class="sub">${lista.length} pruebas</span></form>
    <section class="tarjeta">${tablaPruebas(lista)}</section>`;
  $('#fP').onchange = e => location.hash = '#/pruebas?' + new URLSearchParams([...new FormData(e.currentTarget)].filter(([, x]) => x));
  clicFilas(v);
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
const extraServidor = p => ({ tag: p.tag_nombre, tid: p.tid, central: p.central, descripcion: p.tag_descripcion, tecnico: p.tecnico_nombre || p.tecnico,
  ronda: p.ronda_nombre, estado: p.estado, revisor: p.revisor_nombre || p.revisor, revisada: p.revisada, observaciones_ingeniero: p.observaciones, hash: p.hash,
  urlFoto: n => `api/pruebas/${p.id}/fotos/${n}` });
async function prueba(v, [id]) {
  const d = await api('/api/pruebas/' + id + '?muestras=true');
  const p = d.prueba, pq = paqueteServidor(d), ultimo = d.envios[d.envios.length - 1];
  // Para revisar con contexto: pruebas de este tag que se descartaron en los 30 días previos a esta.
  const previos = p.tid ? await api(`/api/descartes?${new URLSearchParams({ tid: p.tid, hasta: p.inicio, dias: 30 })}`).catch(() => []) : [];
  tituloVista = `Prueba ${fDia(p.inicio)}`;
  v.innerHTML = `${migas('#/pruebas', 'Pruebas')}
    <div class="cabecera"><h2>${esc(tipoTxt(p))} · ${fFecha(p.inicio)}</h2>${chipRes(p.resultado)} ${chipPr(p)}
      <button class="primario" id="btnImprimir">Imprimir / Guardar PDF</button></div>
    ${previos.length ? `<details class="aviso warn no-imprimir" title="Solo para el ingeniero: no aparece en el informe ni en el PDF"><summary><b>Antes de esta prueba se descartaron ${previos.length} prueba${previos.length > 1 ? 's' : ''} de este tag</b> en los 30 días previos
      (${previos.filter(x => x.resultado === 'no_cumple').length} con resultado “no cumple”). Ver detalle</summary>${tablaDescartes(previos)}</details>` : ''}
    ${p.previa_instalacion ? '<div class="aviso info">Prueba <b>previa a la instalación</b>: el sensor se instaló en el tag después de esta prueba.</div>' : ''}
    <div class="sub">${p.tid ? `<a href="#/tag/${p.tid}">Ver el tag</a> · ` : ''}<a href="#/sensor/${p.sensor_id}">Ver el sensor</a> · Recibida ${fFecha(p.recibida)} · ${d.envios.length} envío${d.envios.length === 1 ? '' : 's'}${ultimo ? ` (último: ${fFecha(ultimo.recibido)}, ${esc(ultimo.resultado)})` : ''}</div>
    <div class="informe-ct">${GestorCTInforme.html(pq, extraServidor(p))}</div>
    <section class="tarjeta" id="revision"><h3>Revisión del ingeniero</h3>${revisionHtml(p)}</section>`;
  $('#btnImprimir').onclick = () => GestorCTInforme.imprimir(pq, extraServidor(p));
  const fr = $('#fRev');
  if (fr) fr.onsubmit = async e => {
    e.preventDefault();
    const decision = e.submitter.value, obs = fr.observaciones.value.trim();
    if (decision === 'aprobar' && !confirm('¿Aprobar esta prueba? Una vez aprobada no se puede modificar.')) return;
    try { await api(`/api/pruebas/${id}/revisar`, { json: { decision, observaciones: obs } }); toast(decision === 'aprobar' ? 'Prueba aprobada.' : 'Prueba rechazada.'); navegar(); }
    catch (er) { toast(er.message, true); }
  };
  const ba = $('#btnAsociar'); if (ba) ba.onclick = () => asociar(p);
}
function revisionHtml(p) {
  if (p.estado === 'aprobada' || p.estado === 'rechazada')
    return `<div class="aviso ${p.estado === 'aprobada' ? 'ok' : 'err'}"><b>${EST_PR[p.estado]}</b> por ${esc(p.revisor_nombre || p.revisor)} el ${fFecha(p.revisada)}.${p.observaciones ? `<div>${esc(p.observaciones)}</div>` : ''}</div>`;
  if (p.estado === 'simulada' && !YO.aprobar_simuladas) return '<div class="sub">Las pruebas simuladas no se revisan.</div>';
  const avisoSim = p.estado === 'simulada' ? '<div class="aviso info" style="margin-bottom:8px"><b>Modo práctica:</b> la configuración permite aprobar pruebas simuladas (<span class="mono">PermitirAprobarSimuladas</span>). Si se aprueba, cuenta para el vencimiento del tag como una prueba real.</div>' : '';
  const libre = avisoSim + (!p.tid ? `<div class="aviso warn" style="margin-bottom:8px">Prueba libre: todavía no está asociada a un tag. ${YO.tecnico ? '<button type="button" id="btnAsociar">Asociar a un tag</button>' : ''}</div>` : '');
  if (!YO.admin) return libre + '<div class="sub">Pendiente de aprobación por un administrador.</div>';
  return `${libre}<form id="fRev"><label>Observaciones (obligatorias para rechazar)<textarea name="observaciones" maxlength="2000"></textarea></label>
    <div class="acciones"><button value="rechazar" class="peligro">Rechazar</button><button value="aprobar" class="ok">Aprobar</button></div></form>`;
}
async function asociar(p) {
  const centrales = await api('/api/centrales');
  const f = dialogo('Asociar la prueba a un tag', `<div class="form">
      <label>Central<select name="central">${centrales.map(c => `<option>${esc(c.central)}</option>`).join('')}</select></label>
      <label class="ancho">Tag<select name="tid" required></select></label>
      <label class="check ancho"><input type="checkbox" name="instalar" checked> Registrar además que este sensor quedó instalado en el tag</label></div>`, {
    ok: 'Asociar', alGuardar: async fd => { await api(`/api/pruebas/${p.id}/asociar`, { json: { tid: fd.get('tid'), instalar: fd.get('instalar') === 'on' } }); toast('Prueba asociada.'); navegar(); }
  });
  const cargar = async () => { const ts = await api('/api/tags?central=' + encodeURIComponent(f.central.value)); f.tid.innerHTML = ts.map(t => `<option value="${t.tid}">${esc(t.tag)} · ${esc(t.descripcion || '')}</option>`).join(''); };
  f.central.onchange = cargar; cargar();
}

/* ================= Calendario y rondas (admins) ================= */
async function calendario(v, _, prm) {
  if (!YO.admin) { v.innerHTML = '<div class="aviso warn">Solo para administradores.</div>'; return; }
  const mes = prm.mes || hoyISO().slice(0, 7);
  const [d, todas, usuarios] = await Promise.all([api('/api/calendario?mes=' + mes), api('/api/rondas?cerradas=true'), api('/api/usuarios')]);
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
      for (const { r, o } of cambios) r ? await api('/api/rondas/' + r.id, { method: 'PUT', json: o }) : await api('/api/rondas', { json: o });
      toast(`Plan ${anio} guardado: ${cambios.length} ronda${cambios.length > 1 ? 's' : ''}.`); navegar();
    } catch (e) { toast(e.message, true); b.disabled = false; }
  };
}
/* Ronda: completa (todos los tags de la central) o puntual (solo los tags elegidos: repetir rechazadas, sensores cambiados,
   tags que vencen antes…). Una ronda puntual cuenta su avance solo con sus tags, y en sus fechas solo esos tags están "en ronda". */
async function formRonda(r, tecnicos, nueva = {}) {
  const centrales = await api('/api/centrales');
  const semestre = f => { const d = new Date((f || hoyISO()) + 'T12:00:00'); return `${d.getFullYear()}-S${d.getMonth() < 6 ? 1 : 2}`; };
  const ini = r?.inicio || nueva.inicio || hoyISO(), central = r?.central || nueva.central || centrales[0]?.central;
  const tipo = r?.tipo || nueva.tipo || 'completa', elegidos = new Set(r?.tags || []);
  const f = dialogo(r?.id ? 'Editar ronda' : 'Agregar ronda', `<div class="form">
      <label class="obligatorio">Central<select name="central" ${r?.id ? 'disabled' : ''}>${centrales.map(c => `<option ${c.central === central ? 'selected' : ''}>${esc(c.central)}</option>`).join('')}</select></label>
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
        cerrada: fd.get('cerrada') === 'on', tipo: t, tags: t === 'puntual' ? [...elegidos] : [] };
      r?.id ? await api('/api/rondas/' + r.id, { method: 'PUT', json: o }) : await api('/api/rondas', { json: o });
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
    const [ts, ps] = await Promise.all([api('/api/tags?' + new URLSearchParams({ central: c })), api('/api/pruebas?' + new URLSearchParams({ central: c, simuladas: 'true', limite: 2000 }))]);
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
    for (const t of tags) if (s === 'rechazadas' ? rechazadas.has(t.tid) : s === 'vencen' ? ['vencido', 'por_vencer'].includes(t.estado_cal) : s === 'sin_prueba' ? t.estado_cal === 'sin_prueba' : false) elegidos.add(t.tid);
    pintar();
  });
  if (!r?.id) f.central.onchange = () => { if (!nueva.nombre) f.nombre.value = `${f.central.value} ${semestre(f.inicio.value)}`; elegidos.clear(); tags = []; verTipo(); };
  // Una ronda suele durar dos días: al elegir el inicio, el fin se propone dos días después (se puede cambiar).
  f.inicio.oninput = f.inicio.onchange = () => { if (/^\d{4}-\d{2}-\d{2}$/.test(f.inicio.value)) f.fin.value = sumaDias(f.inicio.value, DIAS_RONDA); };
  const bb = f.querySelector('#btnBorrarRonda');
  if (bb) bb.onclick = async () => { if (!confirm('¿Eliminar la ronda?')) return; try { await api('/api/rondas/' + r.id, { method: 'DELETE' }); $('#dlg').close(); toast('Ronda eliminada.'); navegar(); } catch (e) { $('#dlgErr').textContent = e.message; } };
}

/* ================= Equipo: patrones de referencia y calibraciones del pozo ================= */
// Misma pestaña que en la Estación: allí se hace la calibración; aquí el ingeniero ve los patrones, revisa y aprueba.
const CONF_POZO = { conforme: ['al_dia', 'Conforme'], no_conforme: ['vencido', 'No conforme'] };
async function equipo(v) {
  const [pats, cals] = await Promise.all([api('/api/patrones'), api('/api/calibraciones-pozo')]);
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
      p ? await api('/api/patrones/' + p.id, { method: 'PUT', json: o }) : await api('/api/patrones', { json: o });
      toast('Certificado guardado.'); navegar();
    }
  });
}
async function calpozo(v, [id]) {
  const paq = await api('/api/calibraciones-pozo/' + id);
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
    try { await api(`/api/calibraciones-pozo/${id}/revisar`, { json: { decision, observaciones: obs } }); toast(decision === 'aprobar' ? 'Calibración aprobada.' : 'Calibración rechazada.'); navegar(); }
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

/* ================= Usuarios (admins) ================= */
async function usuarios(v) {
  if (!YO.admin) { v.innerHTML = '<div class="aviso warn">Solo para administradores.</div>'; return; }
  const lista = await api('/api/usuarios');
  const opciones = u => (YO.owner ? ['admin', 'tecnico', 'sin_acceso'] : ['tecnico', 'sin_acceso']).map(r => `<option value="${r}" ${u.rol === r ? 'selected' : ''}>${ROL[r]}</option>`).join('');
  const editable = u => u.rol !== 'owner' && u.cuenta !== YO.cuenta && (u.rol !== 'admin' || YO.owner);
  v.innerHTML = `<div class="cabecera"><h2>Usuarios</h2><button class="primario" id="btnNuevoU">Agregar usuario</button></div>
    <p class="sub">Cada persona entra con su cuenta de Windows de Coopelesca (no hay contraseñas propias). Si alguien entra sin estar en esta lista, queda “sin acceso” hasta que un administrador le asigne un rol.
      ${YO.owner ? '' : 'Solo el owner asigna administradores.'}</p>
    <section class="tarjeta tabla-env"><table><thead><tr><th>Nombre</th><th>Cuenta</th><th>Correo</th><th>Rol</th><th>Último ingreso</th><th></th></tr></thead><tbody>
    ${lista.map(u => `<tr><td>${esc(u.nombre)}</td><td class="mono">${esc(u.cuenta)}</td><td>${esc(u.correo || '')}</td>
      <td>${chip(u.rol === 'sin_acceso' ? 'no_aplica' : u.rol === 'tecnico' ? '' : 'info', ROL[u.rol])}</td><td>${u.ultima ? fFecha(u.ultima) : '<span class="tenue">Nunca entró</span>'}</td>
      <td class="fila">${editable(u) ? `<button data-editar="${esc(u.cuenta)}">Editar</button><button class="peligro" data-borrar="${esc(u.cuenta)}">Eliminar</button>` : ''}</td></tr>`).join('')}
    </tbody></table></section>`;
  const formU = u => dialogo(u ? `Editar usuario · ${u.cuenta}` : 'Agregar usuario', `<div class="form">
      <label class="obligatorio">Cuenta de Windows<input name="cuenta" required maxlength="64" placeholder="jperez" autocomplete="off" ${u ? `value="${esc(u.cuenta)}" readonly` : ''}></label>
      <label class="obligatorio">Nombre completo<input name="nombre" required maxlength="80" autocomplete="off" value="${esc(u && u.nombre !== u.cuenta ? u.nombre : '')}"></label>
      <label class="obligatorio">Rol<select name="rol">${opciones(u || { rol: 'tecnico' })}</select></label></div>
      <p class="sub">La cuenta es el usuario con el que la persona inicia sesión en Windows (lo que va antes de la @ en su correo; en su PC, el comando <span class="mono">whoami</span> la muestra).</p>`,
    { alGuardar: async fd => {
        if (!u && lista.some(x => x.cuenta === String(fd.get('cuenta')).trim().toLowerCase())) throw new Error('Esa cuenta ya está en la lista: use Editar.');
        await api('/api/usuarios/' + encodeURIComponent(fd.get('cuenta')), { method: 'PUT', json: { rol: fd.get('rol'), nombre: fd.get('nombre') } });
        toast(u ? 'Usuario actualizado.' : 'Usuario agregado.'); navegar(); } });
  $('#btnNuevoU').onclick = () => formU(null);
  v.querySelectorAll('[data-editar]').forEach(b => b.onclick = () => formU(lista.find(x => x.cuenta === b.dataset.editar)));
  v.querySelectorAll('[data-borrar]').forEach(b => b.onclick = async () => {
    const u = lista.find(x => x.cuenta === b.dataset.borrar);
    if (!confirm(`¿Eliminar a ${u.nombre} (${u.cuenta})? Solo se puede si la cuenta no tiene historial.`)) return;
    try { await api('/api/usuarios/' + encodeURIComponent(u.cuenta), { method: 'DELETE' }); toast('Usuario eliminado.'); navegar(); }
    catch (e) { toast(e.message, true); }
  });
}

/* ================= Rondas: informe general (solo pruebas aprobadas) y archivo del servidor · admins ================= */
const urlArchivo = (ruta, descargar) => '/api/reportes/archivo?' + new URLSearchParams(descargar ? { ruta, descargar: 'true' } : { ruta });
const fTam = b => b >= 1048576 ? (b / 1048576).toFixed(1) + ' MB' : Math.max(1, Math.round(b / 1024)) + ' KB';
const avanceAprobado = r => {
  const t = r.tags_total || 0, a = r.tags_aprobados || 0;
  return `<div class="fila" title="${a} de ${t} tags con prueba aprobada"><div class="barra-avance" style="flex:1"><i style="width:${t ? 100 * a / t : 0}%"></i></div><span class="sub">${a}/${t}</span></div>`;
};
// La antigua pestaña Rondas quedó dentro de Pruebas (por rondas).
async function rondas() { location.replace('#/pruebas'); }
async function ronda(v, [id]) {
  const d = await api(`/api/rondas/${id}/informe`);
  const r = d.ronda;
  tituloVista = `Ronda ${r.nombre}`;
  const archivos = d.archivos || [];
  const general = archivos.find(a => a.ruta.endsWith('/Informe general de la ronda.html'));
  v.innerHTML = `${migas('#/pruebas', 'Pruebas')}
    <div class="cabecera no-imprimir"><h2>Informe general · ${esc(r.nombre)}</h2>${chip(r.estado, EST_RONDA[r.estado])}<span style="flex:1"></span>
      <a class="boton" href="#/pruebas?central=${encodeURIComponent(r.central)}&ronda_id=${r.id}">Ver todas las pruebas de la ronda</a>
      <button class="primario" onclick="print()">Imprimir / Guardar PDF</button></div>
    <div class="informe-ct">${GestorCTInformeRonda.html(d, { logo: 'comun/logo-coopelesca-electricidad.png', enlace: p => '#/prueba/' + p.id })}</div>
    <section class="tarjeta no-imprimir" style="margin-top:14px"><div class="cabecera-tarjeta"><h3>Archivos guardados en el servidor</h3><span class="sub mono">${esc(d.carpeta)}</span></div>
      <p class="sub">Cada prueba se guarda aquí al aprobarla (informe HTML + JSON original). ${r.estado === 'cerrada'
        ? (general ? 'El informe general se guardó al cerrar la ronda y se actualiza si se aprueba otra prueba.' : 'El informe general se guarda en unos segundos.')
        : 'El informe general se guarda al cerrar la ronda.'}</p>
      ${archivos.length ? `<table><thead><tr><th>Archivo</th><th>Tamaño</th><th>Guardado</th><th></th></tr></thead><tbody>${archivos.map(a => `<tr><td class="mono">${esc(a.ruta.split('/').pop())}</td>
        <td>${fTam(a.bytes)}</td><td>${fFecha(a.modificado)}</td><td>${a.ruta.endsWith('.html') ? `<a href="${urlArchivo(a.ruta)}" target="_blank">Abrir</a> · ` : ''}<a href="${urlArchivo(a.ruta, true)}">Descargar</a></td></tr>`).join('')}</tbody></table>`
        : '<div class="vacio">Todavía no hay pruebas aprobadas de esta ronda.</div>'}</section>`;
}
async function archivo(v) {
  if (!YO.admin) { v.innerHTML = '<div class="aviso warn">Solo para administradores.</div>'; return; }
  const lista = await api('/api/reportes');
  const carpetas = lista.reduce((m, a) => { const c = a.ruta.includes('/') ? a.ruta.slice(0, a.ruta.lastIndexOf('/')) : '(raíz)'; (m.get(c) || m.set(c, []).get(c)).push(a); return m; }, new Map());
  v.innerHTML = `${migas('#/pruebas', 'Pruebas')}<div class="cabecera"><h2>Archivo del servidor</h2><span style="flex:1"></span><button id="btnAct">Actualizar archivo</button></div>
    <p class="sub">Carpetas del servidor con las pruebas <b>aprobadas</b>, una carpeta por central y ronda (más «Fuera de ronda» y «Pruebas libres»; las simuladas del modo práctica van en «_practica»).
      Cada prueba tiene su informe (HTML, se abre sin el Gestor CT) y el JSON original con la huella del acuse. Las carpetas de la Estación son otras, en cada PC.</p>
    ${[...carpetas].map(([c, as]) => `<section class="tarjeta" style="margin-bottom:12px"><div class="cabecera-tarjeta"><h3>📁 ${esc(c)}</h3><span class="sub">${as.length} archivos</span></div>
      <table><tbody>${as.map(a => `<tr><td class="mono">${esc(a.ruta.split('/').pop())}</td><td>${fTam(a.bytes)}</td><td>${fFecha(a.modificado)}</td>
        <td>${a.ruta.endsWith('.html') ? `<a href="${urlArchivo(a.ruta)}" target="_blank">Abrir</a> · ` : ''}<a href="${urlArchivo(a.ruta, true)}">Descargar</a></td></tr>`).join('')}</tbody></table></section>`).join('')
      || '<div class="vacio">Todavía no hay pruebas aprobadas archivadas.</div>'}`;
  $('#btnAct').onclick = async () => { try { const r = await api('/api/reportes/actualizar', { method: 'POST' }); toast(r.mensaje); navegar(); } catch (e) { toast(e.message, true); } };
}

/* ================= Informe imprimible (PDF desde el navegador) ================= */
async function informe(v, _, prm) {
  if (prm.ronda) { location.hash = '#/ronda/' + prm.ronda; return; }   // el informe de una ronda es el general (solo aprobadas)
  const cab = (titulo, sub) => `<div class="inf-cab"><div><h1>${esc(titulo)}</h1><div class="sub">${sub}</div></div>
    <div style="text-align:right"><b>COOPELESCA R.L.</b><div class="sub">Generación · Unidad de Automatización</div><div class="sub">Emitido: ${fFecha(new Date().toISOString())}</div></div></div>`;
  const pie = `<div class="inf-pie">Gestor de Calibraciones de Temperatura (Gestor CT) · Tolerancias según IEC 60751 · Incertidumbre expandida con k = 2 (GUM, JCGM 100).
    Documento generado por el sistema; la aprobación del ingeniero queda registrada con usuario, fecha y huella de los datos.</div>`;
  const barra = `<div class="cabecera no-imprimir"><a href="javascript:history.back()">‹ Volver</a><span style="flex:1"></span><button class="primario" onclick="print()">Imprimir / Guardar PDF</button></div>`;
  if (prm.prueba) {   // el informe de una prueba es el común (mismo de la Estación)
    const d = await api('/api/pruebas/' + prm.prueba + '?muestras=true');
    const pq = paqueteServidor(d), ex = extraServidor(d.prueba);
    v.innerHTML = `<div class="cabecera no-imprimir"><a href="javascript:history.back()">‹ Volver</a><span style="flex:1"></span><button class="primario" id="btnImprimir">Imprimir / Guardar PDF</button></div>
      <div class="informe-ct">${GestorCTInforme.html(pq, ex)}</div>`;
    $('#btnImprimir').onclick = () => GestorCTInforme.imprimir(pq, ex);
    return;
  }
  const central = prm.central;
  if (!central) { v.innerHTML = '<div class="aviso warn">Falta la central.</div>'; return; }
  const [lista, rondas, prs] = await Promise.all([api('/api/tags?central=' + encodeURIComponent(central)), api('/api/rondas?cerradas=true&central=' + encodeURIComponent(central)),
    api('/api/pruebas?' + new URLSearchParams({ central, limite: 2000 }))]);
  const ronda = prm.ronda ? rondas.find(r => String(r.id) === prm.ronda) : null;
  const deRonda = ronda ? prs.filter(p => p.ronda_id === ronda.id) : null;
  const ult = {}; for (const p of (deRonda || prs)) if (p.tid && p.estado !== 'rechazada' && !ult[p.tid]) ult[p.tid] = p;
  const cuenta = k => lista.filter(t => t.estado_cal === k).length;
  v.innerHTML = `${barra}<div class="informe">${cab(`Informe de calibraciones · ${central}`, ronda ? `Ronda ${esc(ronda.nombre)} · ${fDia(ronda.inicio)} – ${fDia(ronda.fin)}` : 'Estado actual de todos los tags de temperatura')}
    <section class="kpis"><div class="kpi info"><b>${lista.length - cuenta('no_aplica')}</b><span>Tags a calibrar</span></div><div class="kpi ok"><b>${cuenta('al_dia')}</b><span>Al día</span></div>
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
  try { YO = await api('/api/yo'); }
  catch (e) { $('#vista').innerHTML = `<div class="aviso err">${esc(e.message)}</div>`; return; }
  $('#yo').innerHTML = `<span>${esc(YO.nombre)}</span>${chip(YO.admin ? 'info' : '', ROL[YO.rol])}${YO.desarrollo ? chip('simulada', 'Desarrollo') : ''}`;
  if (YO.rol === 'sin_acceso') {
    $('#menu').hidden = true;
    $('#vista').innerHTML = `<div class="aviso warn">Hola, ${esc(YO.nombre)}. Su cuenta (<b>${esc(YO.cuenta)}</b>) todavía no tiene acceso al Gestor CT. Pídale a un administrador que lo habilite.</div>`;
    return;
  }
  document.querySelectorAll('[data-admin]').forEach(a => a.hidden = !YO.admin);
  api('/api/sincronizacion').then(s => { $('#sincro').textContent = s.ok ? `Tags sincronizados con el Gestor de Tags · ${fFecha(s.ultima_ok)}` : s.mensaje; $('#sincro').style.color = s.ok ? '' : 'var(--err)'; }).catch(() => { });
  navegar();
})();
