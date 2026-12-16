/* Gestor CP · Gestor de Verificaciones de Presión · página del módulo /cp de TRAZA.
   Vistas: Inicio, Tags (y ficha del tag), Presostatos (mapeo de candidatos), Sensores, Pruebas (y detalle), Plantillas y Patrones. */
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
/* «Buscar tags nuevos en el Historian» (11-12-2026): lee HISTORIAN03 (si no se leyó hace menos de 10 min) y copia aquí enseguida. */
async function buscarHistorian(b) {
  const txt = b.textContent; b.disabled = true;
  const fin = (msg, err) => { b.disabled = false; b.textContent = txt; toast(msg, err); clearTimeout(toast.h); toast.h = setTimeout(() => $('#toast').hidden = true, 12000); };
  try {
    let e = await api('api/historian/buscar', { method: 'POST' });
    for (let i = 0; (e.en_curso ?? e.enCurso) && i < 200; i++) { b.textContent = e.paso || 'Buscando…'; await new Promise(r => setTimeout(r, 3000)); e = await api('api/historian/buscar'); }
    if ((e.en_curso ?? e.enCurso)) return fin('Sigue trabajando: vuelva a abrir la página en un rato.', true);
    fin((e.nuevos?.length ? 'Nuevos: ' + e.nuevos.join(', ') + '. ' : '') + e.mensaje, e.ok === false);
    navegar();
  } catch (x) { fin(x.message, true); }
}
const botonHistorian = () => YO.tecnico ? '<button id="bHist" title="Lee la configuración de HISTORIAN03 y trae los tags nuevos (como máximo una lectura cada 10 min)">Buscar tags nuevos en el Historian</button>' : '';
document.addEventListener('click', ev => { const b = ev.target.closest?.('#bHist'); if (b && !b.disabled) buscarHistorian(b); });
const fSig = (v, d = 3) => v == null || !isFinite(v) ? '—' : (v > 0 ? '+' : '') + Number(v).toFixed(d);
const fPct = v => v == null ? '—' : `${+(v * 100).toFixed(2)} %`;
const fdObj = fd => Object.fromEntries([...fd.entries()].map(([k, v]) => [k, typeof v === 'string' ? v.trim() : v]));
const numO = v => v === '' || v == null ? null : Number(String(v).replace(',', '.'));
const chip = (clase, txt) => `<span class="chip ${esc(clase)}">${esc(txt)}</span>`;
const sel = (nombre, opciones, valor, extra = '') => `<select name="${nombre}" ${extra}>${opciones.map(([v, t]) => `<option value="${esc(v)}" ${String(v) === String(valor ?? '') ? 'selected' : ''}>${esc(t)}</option>`).join('')}</select>`;

/* Estado de un tag en el Gestor CP: [clase del chip, texto] */
const EST = {
  no_aplica: ['no_aplica', 'No se verifica'], por_mapear: ['recibida', 'Sin revisar'], no_presostato: ['no_aplica', 'No es presostato'],
  sin_sensor: ['sin_prueba', 'Sin sensor'], sin_rango: ['vencido', 'Falta rango de placa'], sin_disparo: ['vencido', 'Falta punto de disparo'],
  sin_prueba: ['sin_prueba', 'Sin prueba'], por_aprobar: ['recibida', 'Por aprobar'], cumple: ['cumple', 'Al día'], por_vencer: ['por_vencer', 'Por vencer'], vencido: ['vencido', 'Vencido'], no_cumple: ['no_cumple', 'No cumple'],
  sin_veredicto: ['info', 'Sin veredicto'],
};
const chipEst = e => chip(...(EST[e] || ['info', e]));
const EST_PR = { recibida: 'Por aprobar', aprobada: 'Aprobada', rechazada: 'Rechazada', simulada: 'Simulada', anulada: 'Anulada' };
const RES = { cumple: 'Cumple', no_cumple: 'No cumple', sin_veredicto: 'Sin veredicto' };
const FASE = { verificacion: 'Verificación', as_found: 'As-found', as_left: 'As-left' };
const TIPO_PAT = { calibrador: 'Calibrador', modulo_presion: 'Módulo de presión', bomba: 'Bomba', manometro: 'Manómetro', otro: 'Otro' };
/* Pruebas hechas y NO enviadas: la Estación avisa cada descarte con su motivo (también los de práctica, marcados como simulados). */
const tablaDescartes = l => `<table><thead><tr><th>Fecha</th><th>Tag</th><th>Técnico</th><th>Prueba</th><th>Motivo</th></tr></thead><tbody>${l.map(x => `<tr>
  <td>${fFecha(x.inicio)}<div class="sub">descartada ${fFecha(x.descartada)}</div></td><td>${esc(x.tag_nombre || '—')}<div class="sub">${esc(x.sensor || '')}</div></td>
  <td>${esc(x.tecnico_nombre || x.tecnico)}<div class="sub">${esc(x.estacion || '')}</div></td>
  <td>${esc(FASE[x.fase] || x.fase || '')} ${x.resultado ? chipRes(x.resultado) : ''}${x.error_max_pct != null ? `<div class="sub">error máx. ${fSig(x.error_max_pct, 3)} %</div>` : ''}${x.simulada ? ' ' + chip('simulada', 'Simulada') : ''}</td>  <td>${esc(x.motivo)}</td></tr>`).join('')}</tbody></table>`;
const EST_PAT = { vigente: ['cumple', 'Vigente'], por_vencer: ['por_vencer', 'Por vencer'], vencido: ['vencido', 'Vencido'], sin_fecha: ['info', 'Sin fecha'] };
const ROL = { owner: 'Owner', admin: 'Administrador', tecnico: 'Técnico', sin_acceso: 'Sin acceso' };
const chipPr = p => chip(p.estado, EST_PR[p.estado] || p.estado);
const chipRes = r => r ? chip(r, RES[r] || r) : '';
const sensorTxt = (marca, modelo, serie) => [marca, modelo].filter(Boolean).join(' ') + (serie ? ` · S/N ${serie}` : '') || '—';
const EST_RONDA = { programada: ['info', 'Programada'], en_curso: ['por_vencer', 'En curso'], atrasada: ['vencido', 'Atrasada'], cerrada: ['cumple', 'Cerrada'] };
const chipRonda = r => chip(...(EST_RONDA[r.estado] || ['info', r.estado]));
const rondaTxt = r => r.nombre.toUpperCase().startsWith(r.central.toUpperCase()) ? r.nombre : `${r.central} · ${r.nombre}`;
const rangoTxt = (a, b) => a == null || b == null ? '—' : `${+a}–${+b} bar`;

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

/* ---------- Enrutador ---------- */
const RUTAS = { '': inicio, rondas, tags, tag, presostatos, sensores, sensor, pruebas, prueba, plantillas, patrones, ronda };
async function navegar() {
  const [ruta, qs] = (location.hash.replace(/^#\/?/, '') || '').split('?');
  const [nombre, ...resto] = ruta.split('/');
  const params = Object.fromEntries(new URLSearchParams(qs || ''));
  document.querySelectorAll('#menu a').forEach(a => a.setAttribute('aria-current', a.getAttribute('href') === '#/' + nombre ? 'page' : 'false'));
  const v = $('#vista'); const fn = RUTAS[nombre];
  if (!fn) { v.innerHTML = '<div class="vacio">Página no encontrada.</div>'; return; }
  if (aVisor()) return;
  if (VISOR) apilarV();
  try { await fn(v, resto.map(decodeURIComponent), params); }
  catch (e) { v.innerHTML = `<div class="aviso warn">${esc(e.message)}</div>`; }
}
window.addEventListener('hashchange', navegar);
/* Visor de TRAZA (16-12-2026): las pruebas y los tags se abren en un visor del portal, la misma pantalla desde Metrología, Temperatura o Presión.
   ?visor=1: esta página ES el visor (Volver en el primer paso, o Esc, lo cierran y se vuelve por donde se llegó).
   Dentro del portal sin visor: ir a #/prueba/… o #/tag/… se pide al portal y esta pantalla queda como estaba. */
const VISOR = new URLSearchParams(location.search).has('visor');
const PORTAL_VISOR = (() => { try { return window.top !== window ? window.top.TRAZA_VISOR || null : null; } catch { return null; } })();
let hashAnterior = null;
function aVisor() {
  const h = location.hash;
  if (!VISOR && PORTAL_VISOR && hashAnterior !== null && /^#\/(prueba|tag)\//.test(h)) { history.replaceState(null, '', hashAnterior); PORTAL_VISOR.abrir('cp', h.slice(2)); return true; }
  hashAnterior = h; return false;
}
function cerrarVisor() { try { window.parent.TRAZA_VISOR?.cerrar(); } catch { } }
if (VISOR) {
  document.head.insertAdjacentHTML('beforeend', '<style>header.barra { display: none !important; } main { padding-top: 18px; }</style>');
  const f0 = window.fetch.bind(window);   // aprobar, corregir…: al cerrar el visor, el portal refresca lo de abajo
  window.fetch = (u, o) => { const r = f0(u, o); if (o?.method && o.method !== 'GET') r.then(x => { if (x.ok) try { window.parent.TRAZA_VISOR.cambio = true; } catch { } }, () => { }); return r; };
  document.addEventListener('keydown', e => {
    if (e.key !== 'Escape' || e.defaultPrevented || document.querySelector('dialog[open]') || document.querySelector('.migas .volver') || e.target.matches?.('textarea, input, select')) return;
    cerrarVisor();
  });
}
const volver = (destino, etiqueta) => `<div class="migas"><button type="button" class="volver" onclick="volverA('${esc(destino)}')">← ${esc(VISOR && pilaV.length < 2 ? "Volver" : etiqueta)}</button></div>`;
const pilaV = [];   // en el visor: pasos dados dentro (el primero cierra)
function apilarV() { const h = location.hash; if (pilaV.length >= 2 && pilaV[pilaV.length - 2] === h) pilaV.pop(); else if (pilaV[pilaV.length - 1] !== h) pilaV.push(h); }
function volverA(d) { if (VISOR) return pilaV.length < 2 ? cerrarVisor() : history.back(); history.length > 1 ? history.back() : location.hash = d; }
const irA = h => { location.hash = h; };
// Filtros en la dirección: cambiar un filtro reescribe el hash (así «volver» conserva la lista como estaba).
function filtrar(base, form) {
  const q = new URLSearchParams(); for (const [k, v] of new FormData(form)) if (String(v).trim()) q.set(k, String(v).trim());
  history.replaceState(null, '', `#/${base}${q.size ? '?' + q : ''}`); navegar();
}

/* ================= Inicio ================= */
async function inicio(v) {
  const d = await api('api/tablero'); const e = d.por_estado || {};
  const kpi = (n, t, h, cls = '') => `<a class="kpi ${cls}" href="${h}"><b>${n ?? 0}</b><span>${esc(t)}</span></a>`;
  v.innerHTML = `<div class="cabecera"><h2>${YO.admin ? 'Tablero de verificaciones' : 'Mi trabajo'}</h2><span class="sub">Vence: cada año · aviso ${d.aviso_dias} días antes</span><span style="flex:1"></span>
      ${botonHistorian()}</div>
    ${d.sincronizacion.ok || !d.sincronizacion.ultima ? '' : `<div class="aviso warn">${esc(d.sincronizacion.mensaje)}</div>`}
    ${(() => {   // 16-12-2026: 5 indicadores que cuentan la historia de los sensores a verificar (transmisores y presostatos confirmados)
      const n = k => e[k] || 0, sinAprob = n('sin_sensor') + n('sin_rango') + n('sin_disparo') + n('sin_prueba') + n('por_aprobar') + n('sin_veredicto');
      const base = n('cumple') + n('por_vencer') + n('vencido') + n('no_cumple') + sinAprob;
      const des = [[n('sin_sensor'), 'sin sensor registrado', 'sin_sensor'], [n('sin_rango') + n('sin_disparo'), 'sin datos de placa', 'sin_rango'], [n('sin_prueba'), 'sin prueba', 'sin_prueba'],
        [n('por_aprobar'), 'con prueba por aprobar', 'por_aprobar'], [n('sin_veredicto'), 'sin veredicto', 'sin_veredicto']].filter(x => x[0]);
      const pat = d.patrones_vencidos ? `<a class="aviso err" href="#/patrones" style="display:block">${d.patrones_vencidos} patrón${d.patrones_vencidos === 1 ? '' : 'es'} vencido${d.patrones_vencidos === 1 ? '' : 's'}${d.patrones_por_vencer ? ` y ${d.patrones_por_vencer} por vencer` : ''} ›</a>`
        : d.patrones_por_vencer ? `<a class="aviso warn" href="#/patrones" style="display:block">${d.patrones_por_vencer} patrón${d.patrones_por_vencer === 1 ? '' : 'es'} vence${d.patrones_por_vencer === 1 ? '' : 'n'} en los próximos ${d.aviso_dias} días ›</a>` : '';
      // Mismo diseño que el tablero de temperatura (16-12-2026); presión no tiene vencimientos de tags.
      return `<div class="kpis">
        <a class="kpi info" href="#/tags"><b>${base}</b><span>Tags a verificar</span></a>
        <a class="kpi ok" href="#/tags?estado=cumple"><b>${n('cumple')}</b><span>Al día</span></a>
        <a class="kpi warn" href="#/tags?estado=por_vencer"><b>${n('por_vencer')}</b><span>Por vencer</span></a>
        <a class="kpi err" href="#/tags?estado=vencido"><b>${n('vencido')}</b><span>Vencidos</span></a>
        <a class="kpi err" href="#/tags?estado=no_cumple" title="Su última prueba aprobada NO cumple: hay que volver a verificar o cambiar el sensor"><b>${n('no_cumple')}</b><span>Requieren nueva verificación</span></a>
        <a class="kpi" href="#/tags?estado=${des[0]?.[2] || 'sin_prueba'}" title="${esc(des.map(x => `${x[0]} ${x[1]}`).join(' · '))}"><b>${sinAprob}</b><span>Sin prueba aprobada</span></a>
        ${YO.admin ? `<a class="kpi warn" href="#/pruebas?estado=recibida"><b>${d.pruebas_por_aprobar || 0}</b><span>Por aprobar</span></a>` : ''}
      </div>      ${pat}
      ${n('por_mapear') ? `<p class="sub"><a href="#/presostatos?revision=sin_revisar">${n('por_mapear')} posibles presostatos sin revisar ›</a></p>` : ''}`;
    })()}
    ${YO.admin ? `<p class="sub">${d.respaldo?.error ? `<span class="chip vencido">Respaldo con error</span> ${esc(d.respaldo.error)}` : d.respaldo?.archivo ? `Último respaldo de la base: ${fFecha(d.respaldo.fecha)} (${esc(d.respaldo.archivo)}, ${Math.round(d.respaldo.bytes / 1024)} KB)` : "Respaldo diario de la base: todavía no hay ninguno"} · carpeta <span class="mono">${esc(d.respaldo?.carpeta || "—")}</span>${d.descartes_30d ? ` · ${d.descartes_30d} prueba(s) descartada(s) en la Estación en los últimos 30 días` : ""}.</p>` : ""}
    <div class="rejilla" style="margin-top:14px">
      <div class="tarjeta"><h3>Pruebas por aprobar${d.n_por_aprobar_viejas ? ` <span class="chip por_vencer">${d.n_por_aprobar_viejas} con más de 7 días</span>` : ''}</h3>
        <table><thead><tr><th>Recibida</th><th>Tag</th><th>Técnico</th><th>Resultado</th></tr></thead><tbody>
        ${(d.lista_por_aprobar || []).map(p => `<tr class="clic" onclick="irA('#/prueba/${p.id}')"><td>${fFecha(p.recibida)}</td><td style="overflow-wrap:anywhere"><b>${esc(p.tag_nombre || '—')}</b><div class="sub">${esc(p.central || '')} · ${esc(p.tipo)}</div></td>
          <td>${esc(p.tecnico_nombre || p.tecnico)}</td><td>${chipRes(p.resultado)}</td></tr>`).join('') || '<tr><td colspan="4" class="vacio">No hay pruebas esperando revisión.</td></tr>'}</tbody></table>
        ${d.pruebas_por_aprobar > (d.lista_por_aprobar || []).length ? `<p class="sub"><a href="#/pruebas?estado=recibida">Ver las ${d.pruebas_por_aprobar}</a></p>` : ''}</div>
      <div class="tarjeta"><h3>Vencimientos de patrones (próximos ${d.aviso_dias} días)</h3>
        <table><thead><tr><th>Patrón</th><th>Serie</th><th>Certificado</th><th>Vence</th></tr></thead><tbody>
        ${(d.patrones_vencimiento || []).map(x => `<tr class="clic" onclick="irA('#/patrones')"><td>${esc(TIPO_PAT[x.tipo] || x.tipo)} ${esc([x.marca, x.modelo].filter(Boolean).join(' '))}</td><td>${esc(x.serie)}</td><td>${esc(x.certificado || '—')}</td>
          <td>${fDia(x.vence)} ${x.vence < d.hoy ? chip('vencido', 'Vencido') : chip('por_vencer', 'Por vencer')}</td></tr>`).join('') || '<tr><td colspan="4" class="vacio">Ningún patrón vence pronto.</td></tr>'}</tbody></table></div>
      ${(d.no_cumplen_recientes || []).length ? `<div class="tarjeta"><h3>No cumplieron (últimos 90 días)</h3>
        <table><thead><tr><th>Fecha</th><th>Tag</th><th>Error máx.</th><th>Estado</th></tr></thead><tbody>
        ${d.no_cumplen_recientes.map(p => `<tr class="clic" onclick="irA('#/prueba/${p.id}')"><td>${fFecha(p.inicio)}</td><td style="overflow-wrap:anywhere"><b>${esc(p.tag_nombre || '—')}</b><div class="sub">${esc(p.central || '')}</div></td>
          <td>${p.error_max_pct != null ? fSig(p.error_max_pct, 3) + ' %' : '—'}</td><td>${chipPr(p)}</td></tr>`).join('')}</tbody></table></div>` : ''}
    </div>
    <div class="tarjeta"><h3>Rondas</h3>
    ${d.rondas_conectadas ? '' : '<div class="aviso warn">El calendario central de rondas no está conectado (TRAZA sin SQL Server): no se asignan rondas.</div>'}
    <table><thead><tr><th>Ronda</th><th>Fechas</th><th>Estado</th><th class="num">Presión probados</th><th class="num">Aprobados</th><th class="num">Por aprobar</th></tr></thead>
    <tbody>${(d.rondas || []).map(r => `<tr class="clic" onclick="irA('#/ronda/${r.id}')" title="Abrir la ronda"><td><a href="#/ronda/${r.id}"><b>${esc(rondaTxt(r))}</b></a>${r.tipo === 'puntual' ? ' <span class="sub">puntual</span>' : ''}</td>
      <td>${fDia(r.inicio)} – ${fDia(r.fin)}</td><td>${chipRonda(r)}</td><td class="num">${r.tags_probados} / ${r.tags_total}</td><td class="num">${r.tags_aprobados}</td><td class="num">${r.n_por_aprobar}</td></tr>`).join('')
      || '<tr><td colspan="6" class="vacio">Todavía no hay rondas. Las rondas se programan en TRAZA › Metrología.</td></tr>'}</tbody></table></div>
    <div class="tarjeta"><h3>Por central</h3>
    <table><thead><tr><th>Central</th><th class="num">Transmisores</th><th class="num">Presostatos</th><th class="num">Candidatos sin revisar</th><th class="num">Con sensor</th></tr></thead>
    <tbody>${d.centrales.map(c => `<tr class="clic" onclick="irA('#/tags?central=${encodeURIComponent(c.central)}')"><td>${esc(c.central)}</td>
      <td class="num">${c.transmisores}</td><td class="num">${c.presostatos}</td><td class="num">${c.por_mapear}</td><td class="num">${c.con_sensor}</td></tr>`).join('')
      || '<tr><td colspan="5" class="vacio">Todavía no hay tags: se copian solos de TRAZA en un minuto.</td></tr>'}</tbody></table></div>
    <p class="sub">El rango y la tolerancia de cada prueba salen de la placa y la hoja técnica del sensor, no del Historian.</p>`;
}

/* ================= Rondas (historial por central, año, ronda y unidad; vista común con temperatura) ================= */
async function rondas(v, _, p) {
  await HistorialRondas.vista(v, p, {
    api, esc, fDia, fFecha, chip, chipRes, toast, admin: !!YO.admin, ruta: 'rondas', magnitud: 'presión', verSimuladas: YO.aprobar_simuladas,
    chipRonda, porAprobar: x => x.estado === 'recibida' || (YO.aprobar_simuladas && x.estado === 'simulada'),
    tablaPruebas: ps => tablaPruebas(ps, true),
    accionesRonda: r => `<a class="btn-informe" href="#/ronda/${r.id}" title="Vista técnica de la ronda: tags y pruebas de presión">Ver</a>`,
  });
}

/* ================= Ronda (del calendario central; aquí solo se ve el avance de presión) ================= */
const EST_TR = { pendiente: ['info', 'Pendiente'], por_aprobar: ['por_vencer', 'Por aprobar'], aprobada: ['cumple', 'Aprobada'], rechazada: ['vencido', 'Rechazada'] };
async function ronda(v, [id]) {
  const d = await api('api/rondas/' + id); const r = d.ronda;
  v.innerHTML = `${volver('#/rondas', 'Rondas')}
    <div class="cabecera"><h2>Ronda ${esc(rondaTxt(r))}</h2>${chipRonda(r)}
      <span class="fila"><a class="btn-informe" href="api/rondas/${r.id}/informe" target="_blank" rel="noopener" title="El informe de presión de esta ronda, en una pestaña nueva">Informe de presión</a></span></div>
    <p class="sub">El cierre de la ronda, su informe general (temperatura y presión), SharePoint y el correo se gestionan en Metrología.</p>
    <div class="tarjeta"><dl class="kv">
      <dt>Fechas</dt><dd>${fDia(r.inicio)} – ${fDia(r.fin)}</dd><dt>Alcance</dt><dd>${r.tipo === 'puntual' ? 'Puntual (solo los tags elegidos)' : 'Completa'} · ${esc(HistorialRondas.unidadesTxt(r.unidad_gen))}</dd>
      <dt>Técnicos</dt><dd>${esc((r.tecnicos || []).join(', ') || '—')}</dd>${r.notas ? `<dt>Notas</dt><dd>${esc(r.notas)}</dd>` : ''}
      <dt>Presión</dt><dd>${r.tags_probados} de ${r.tags_total} tags probados · ${r.tags_aprobados} aprobados · ${r.n_por_aprobar} pruebas por aprobar</dd>
      ${r.cerrada_por ? `<dt>Cerrada</dt><dd>${esc(r.cerrada_por)} · ${fFecha(r.cerrada_en)}</dd>` : ''}</dl>
      <p class="sub">La ronda se crea, edita y cierra en TRAZA › Metrología; es la misma ronda para temperatura y presión.</p></div>
    <div class="tarjeta"><h3>Tags de presión de la ronda</h3>
    <table><thead><tr><th>Tag</th><th>Unidad</th><th>Sensor</th><th>En la ronda</th><th>Resultado</th></tr></thead>
    <tbody>${d.tags.map(t => `<tr class="clic" onclick="irA('${t.prueba_ronda ? '#/prueba/' + t.prueba_ronda : '#/tag/' + encodeURIComponent(t.tid)}')">
      <td><b>${esc(t.tag)}</b><div class="sub mono">${esc(t.tid)}</div></td><td>${esc(t.unidad_gen || '')}</td>
      <td>${t.sensor_id ? esc(sensorTxt(t.sensor_marca, t.sensor_modelo, t.sensor_serie)) : '<span class="sub">sin sensor</span>'}</td>
      <td>${chip(...(EST_TR[t.estado_ronda] || ['info', t.estado_ronda]))}</td><td>${chipRes(t.resultado_ronda)}</td></tr>`).join('')
      || '<tr><td colspan="5" class="vacio">La ronda no abarca tags de presión.</td></tr>'}</tbody></table></div>
    ${d.pruebas.length ? `<div class="tarjeta"><h3>Pruebas de presión en la ronda</h3><table><thead><tr><th>Inicio</th><th>Tag</th><th>Técnico</th><th>Resultado</th><th>Estado</th></tr></thead>
    <tbody>${d.pruebas.map(p => `<tr class="clic" onclick="irA('#/prueba/${p.id}')"><td>${fFecha(p.inicio)}</td><td>${esc(p.tag_nombre || '—')}</td><td>${esc(p.tecnico_nombre || p.tecnico)}</td>
      <td>${chipRes(p.resultado)}</td><td>${chipPr(p)}</td></tr>`).join('')}</tbody></table></div>` : ''}`;
  // Documentos de la ronda (15-12-2026): informe general con temperatura y presión, .zip, SharePoint y correo (ronda_documentos.js, igual en /ct).
  // Metrología (15-12-2026): informe general, SharePoint y correo de la ronda se gestionan en TRAZA › Metrología.
}

/* ================= Tags ================= */
async function tags(v, _, p) {
  const [lista, centrales] = await Promise.all([
    api('api/tags?' + new URLSearchParams(Object.entries({ central: p.central || '', clase: p.clase || '', estado: p.estado || '', q: p.q || '' }))),
    api('api/centrales')]);
  v.innerHTML = `<div class="cabecera"><h2>Verificación por tag · presión</h2><span class="sub">${lista.length} tags</span>${botonHistorian()}</div>
    <form class="filtros" id="fTags" onsubmit="event.preventDefault()">
      ${sel('central', [['', 'Todas las centrales'], ...centrales.map(c => [c.central, c.central])], p.central)}
      ${sel('clase', [['', 'Transmisores y presostatos'], ['transmisor', 'Transmisores (bar)'], ['presostato', 'Presostatos'], ['candidato', 'Candidatos']], p.clase)}
      ${sel('estado', [['', 'Cualquier estado'], ...Object.entries(EST).map(([k, x]) => [k, x[1]])], p.estado)}
      <input name="q" placeholder="Buscar tag, descripción o serie" value="${esc(p.q || '')}">
    </form>
    <table><thead><tr><th>Tag</th><th>Central</th><th>Descripción</th><th>Sensor</th><th>Rango técnico</th><th class="num">Tol.</th><th>Plantilla</th><th>Vence</th><th>Estado</th></tr></thead>
    <tbody>${lista.filter(t => p.clase || t.clase === 'transmisor' || t.es_presostato === 1).map(t => `<tr class="clic" onclick="irA('#/tag/${encodeURIComponent(t.tid)}')">
      <td><b>${esc(t.tag)}</b><div class="sub mono">${esc(t.tid)}</div></td><td>${esc(t.central)} ${t.unidad_gen ? `<span class="sub">${esc(t.unidad_gen)}</span>` : ''}</td>
      <td>${esc(t.descripcion)}</td><td>${t.sensor_id ? esc(sensorTxt(t.sensor_marca, t.sensor_modelo, t.sensor_serie)) : '—'}</td>
      <td>${t.sensor_tipo === 'presostato' ? `Disparo ${fNum(t.punto_disparo, 2)} bar` : rangoTxt(t.rango_min, t.rango_max)}</td>
      <td class="num">${t.tolerancia_pct ?? t.exactitud_pct ?? '—'}${(t.tolerancia_pct ?? t.exactitud_pct) != null ? ' %' : ''}</td>
      <td>${t.clase === 'transmisor' ? esc(t.puntos_json ? 'Manual' : t.plantilla || 'Por defecto') : '—'}</td><td>${t.vence ? `${fDia(t.vence)}<div class="sub">${t.dias_para_vencer < 0 ? `hace ${-t.dias_para_vencer} días` : `en ${t.dias_para_vencer} días`}</div>` : '—'}</td><td>${chipEst(t.estado_cp)}</td></tr>`).join('')
      || '<tr><td colspan="9" class="vacio">Ningún tag con estos filtros.</td></tr>'}</tbody></table>
    <p class="sub">Sin filtro de clase se muestran los transmisores en bar y los candidatos confirmados como presostato. Los candidatos se revisan en «Presostatos».</p>`;
  const f = $('#fTags'); f.querySelectorAll('select').forEach(s => s.onchange = () => filtrar('tags', f));
  f.q.onchange = () => filtrar('tags', f);
}

async function tag(v, [tid]) {
  const [d, conf, plantillasL, descartes] = await Promise.all([api('api/tags/' + encodeURIComponent(tid)), api(`api/tags/${encodeURIComponent(tid)}/configuracion`), api('api/plantillas'),
    api('api/descartes?tid=' + encodeURIComponent(tid)).catch(() => [])]);
  const t = d.tag, inst = d.instalaciones.find(i => !i.hasta);
  const esTr = t.clase === 'transmisor';
  v.innerHTML = `${volver('#/tags', 'Verificación por tag')}
    <div class="cabecera"><h2>${esc(t.tag)}</h2>${chipEst(t.estado_cp)}</div>
    <div class="rejilla">
      <div class="tarjeta"><h3>Tag</h3><dl class="kv">
        <dt>ID TRAZA</dt><dd class="mono">${esc(t.tid)}</dd><dt>Nombre propuesto</dt><dd>${esc(t.nombre_propuesto || '—')}</dd>
        <dt>Central</dt><dd>${esc(t.central)} ${esc(t.unidad_gen || '')}</dd><dt>Descripción</dt><dd>${esc(t.descripcion || '—')}</dd>
        <dt>Clase</dt><dd>${esTr ? (t.clase_manual ? 'Transmisor 4-20 mA (puesto a mano: el tag no tiene unidad en TRAZA)' : 'Transmisor (unidad bar en TRAZA)') : t.es_presostato === 1 ? 'Presostato (confirmado)' : 'Candidato a presostato'}</dd>
        <dt>Rango en el Historian</dt><dd>${rangoTxt(t.min_eu, t.max_eu)} <span class="sub">(referencia; no se usa en la prueba)</span></dd>
        ${t.baja ? '<dt>Baja</dt><dd>' + chip('no_aplica', 'De baja en TRAZA') + '</dd>' : ''}
        ${!t.aplica ? `<dt>No se verifica</dt><dd>${esc(t.motivo_no_aplica)}</dd>` : ''}
      </dl>
      ${YO.tecnico ? `<div class="acciones">${YO.admin ? `<button id="bAlcance">${t.aplica ? 'Marcar «no se verifica»' : 'Volver a verificar'}</button>` : ''}
        ${esTr ? `<button id="bPlantilla">Puntos de prueba</button>` : ''}</div>` : ''}</div>
      <div class="tarjeta"><h3>Sensor instalado</h3>${inst ? `<dl class="kv">
        <dt>Sensor</dt><dd><a href="#/sensor/${inst.sensor_id}">${esc(sensorTxt(inst.marca, inst.modelo, inst.serie))}</a> <span class="sub">#${inst.sensor_id}</span></dd>
        <dt>Tipo</dt><dd>${esc(inst.tipo)}</dd>${inst.tipo === 'transmisor' ? `<dt>Rango técnico</dt><dd>${rangoTxt(inst.rango_min, inst.rango_max)}</dd>` : ''}<dt>Rango de operación</dt><dd>${rangoTxt(inst.operacion_min, inst.operacion_max)}</dd>
        <dt>Desde</dt><dd>${fFecha(inst.desde)} · ${esc(inst.por_nombre || inst.por || '')}</dd></dl>` : '<p class="vacio">Sin sensor.</p>'}
        ${YO.tecnico && t.aplica && (esTr || t.es_presostato === 1) ? `<div class="acciones"><button class="primario" id="bInstalar">${inst ? 'Cambiar sensor' : 'Instalar sensor'}</button>
          ${inst ? '<button id="bRetirar">Retirar</button>' : ''}</div>` : ''}</div>
      <div class="tarjeta"><h3>Configuración para la Estación</h3>
        ${conf.listo ? '<div class="aviso ok">Listo para probar.</div>' : `<div class="aviso warn">Falta:<ul>${conf.faltan.map(x => `<li>${esc(x)}</li>`).join('')}</ul></div>`}
        <dl class="kv"><dt>Tipo</dt><dd>${esc(conf.tipo)}</dd><dt>Fases</dt><dd>${conf.fases.map(x => FASE[x]).join(', ')}</dd>
        ${conf.tipo === 'transmisor' ? `<dt>Tolerancia</dt><dd>${conf.tolerancia_pct != null ? conf.tolerancia_pct + ' % del alcance' : '—'}</dd>
          <dt>Puntos</dt><dd>${conf.plantilla ? `${esc(conf.plantilla.nombre)}: ${conf.plantilla.puntos.map(x => +(x * 100).toFixed(1)).join(" → ")} %${conf.sensor?.rango_min != null && conf.sensor?.rango_max != null ? `<div class="sub">${conf.plantilla.puntos.map(x => +(conf.sensor.rango_min + x * (conf.sensor.rango_max - conf.sensor.rango_min)).toFixed(3)).join(" → ")} bar</div>` : ""}` : "—"}</dd>`
        : conf.presostato ? `<dt>Disparo</dt><dd>${fNum(conf.presostato.punto_disparo, 2)} bar ${conf.presostato.sube === false ? '(bajando)' : '(subiendo)'} ± ${conf.presostato.tolerancia ?? '—'}</dd>
          <dt>Banda muerta</dt><dd>${conf.presostato.banda_min ?? '—'} a ${conf.presostato.banda_max ?? '—'} bar</dd>` : ''}</dl></div>
    </div>
    <div class="tarjeta"><h3>Pruebas</h3>${tablaPruebas(d.pruebas, false)}</div>
    ${descartes.length ? `<div class="tarjeta"><h3>Pruebas descartadas en la Estación</h3>${tablaDescartes(descartes)}</div>` : ""}
    <div class="tarjeta"><h3>Historial de sensores</h3><table><thead><tr><th>Sensor</th><th>Desde</th><th>Hasta</th><th>Motivo</th></tr></thead><tbody>
      ${d.instalaciones.map(i => `<tr><td><a href="#/sensor/${i.sensor_id}">${esc(sensorTxt(i.marca, i.modelo, i.serie))}</a></td><td>${fFecha(i.desde)}</td><td>${i.hasta ? fFecha(i.hasta) : chip('cumple', 'Instalado')}</td>
        <td>${esc(i.motivo || '')}${i.motivo_retiro ? ` <span class="sub">Retiro: ${esc(i.motivo_retiro)}</span>` : ''}</td></tr>`).join('') || '<tr><td colspan="4" class="vacio">Nunca tuvo sensor.</td></tr>'}</tbody></table></div>`;

  $('#bAlcance')?.addEventListener('click', () => t.aplica
    ? dialogo('No se verifica', `<label class="obligatorio">Motivo<textarea name="m" rows="3" required></textarea></label>`, {
        alGuardar: async fd => { await api(`api/tags/${encodeURIComponent(tid)}/alcance`, { method: 'PUT', json: { aplica: false, motivo: fd.get('m') } }); navegar(); } })
    : api(`api/tags/${encodeURIComponent(tid)}/alcance`, { method: 'PUT', json: { aplica: true } }).then(navegar, x => toast(x.message, true)));
  $('#bPlantilla')?.addEventListener('click', () => dialogoPuntos(t, plantillasL));
  $('#bInstalar')?.addEventListener('click', () => instalar(t, esTr ? 'transmisor' : 'presostato'));
  $('#bRetirar')?.addEventListener('click', () => dialogo('Retirar sensor', `<label class="obligatorio">Motivo<textarea name="m" rows="3" required></textarea></label>`, {
    ok: 'Retirar', alGuardar: async fd => { await api(`api/instalaciones/${inst.id}/retirar`, { json: { motivo: fd.get('m') } }); navegar(); } }));
}

/* Puntos de prueba del tag: una plantilla o puntos escritos a mano (en bar o en % del rango de placa).
   Se guardan como fracciones del rango, igual que las plantillas: la Estación los usa sin cambios. */
function dialogoPuntos(t, plantillasL) {
  const hayRango = t.rango_min != null && t.rango_max != null && t.rango_max > t.rango_min;
  const alc = hayRango ? t.rango_max - t.rango_min : null;
  const actuales = t.puntos_json ? JSON.parse(t.puntos_json) : null;
  // Si los puntos manuales suben y vuelven por los mismos, se muestra solo la subida con «volver bajando» marcado.
  let subida = actuales, espejo = false;
  if (actuales && actuales.length >= 3 && actuales.length % 2 === 1) {
    const m = (actuales.length - 1) / 2, a = actuales.slice(0, m + 1);
    if (a.every((x, i) => i === 0 || x > a[i - 1]) && actuales.slice(m).every((x, i) => Math.abs(x - a[m - i]) < 1e-9)) { subida = a; espejo = true; }
  }
  const unidadIni = hayRango ? 'bar' : 'pct';
  const aTexto = (fr, u) => (fr || []).map(x => u === 'bar' ? +(t.rango_min + x * alc).toFixed(4) : +(x * 100).toFixed(2)).join(' ');
  const f = dialogo("Puntos de prueba", `<div class="form" style="grid-template-columns:1fr">
      <label>Puntos ${sel('p', [['', 'La plantilla por defecto'], ...plantillasL.filter(x => x.activo).map(x => [x.id, `${x.nombre} (${x.puntos.map(y => +(y * 100).toFixed(1)).join('-')} %)`]),
        ['manual', 'Manual: escribir los puntos de este tag']], actuales ? 'manual' : t.plantilla_id)}</label>
      <div id="pManual" style="display:contents">
        <label>Unidad ${sel('u', [...(hayRango ? [['bar', `bar (rango de placa ${rangoTxt(t.rango_min, t.rango_max)})`]] : []), ['pct', '% del rango de placa']], unidadIni)}</label>
        <label>Puntos, en el orden de la prueba<input name="v" autocomplete="off" placeholder="${hayRango ? 'Ejemplo: 0 10 20 30' : 'Ejemplo: 0 25 50 75 100'}" value="${esc(aTexto(subida, unidadIni))}"></label>
        <label class="check"><input type="checkbox" name="espejo" ${!actuales || espejo ? 'checked' : ''}> Volver bajando por los mismos puntos</label>
        <p class="sub">Sepárelos con espacios. Decimales con punto o coma (2,5). De 2 a 21 puntos en total, dentro del rango de placa.</p>
        <div class="aviso" id="pVista"></div>
      </div>
      <p class="sub">Cada sensor tiene capacidades distintas: elija lo que corresponda a este tag.</p></div>`, {
    alGuardar: async fd => {
      if (fd.get('p') === 'manual') {
        const r = calcular();
        if (r.error) throw new Error(r.error);
        await api(`api/tags/${encodeURIComponent(t.tid)}/plantilla`, { method: 'PUT', json: { puntos: r.fr } });
      } else await api(`api/tags/${encodeURIComponent(t.tid)}/plantilla`, { method: 'PUT', json: { plantilla_id: numO(fd.get('p')) } });
      toast('Puntos guardados.'); navegar();
    } });
  let unidad = unidadIni;
  function calcular() {
    const txt = f.v.value.trim();
    if (!txt) return { error: 'Escriba los puntos.' };
    const vals = txt.split(/[\s;→]+/).filter(Boolean).map(x => Number(x.replace(',', '.')));
    if (vals.some(x => !isFinite(x))) return { error: 'Hay un valor que no es un número. Sepárelos con espacios.' };
    let fr = vals.map(x => unidad === 'bar' ? (x - t.rango_min) / alc : x / 100).map(x => Math.abs(x) < 1e-9 ? 0 : Math.abs(x - 1) < 1e-9 ? 1 : x);
    if (fr.some(x => x < 0 || x > 1)) return { error: `Hay puntos fuera del rango de placa (${unidad === 'bar' ? rangoTxt(t.rango_min, t.rango_max) : '0 a 100 %'}).` };
    if (f.espejo.checked) fr = fr.concat(fr.slice(0, -1).reverse());
    if (fr.length < 2 || fr.length > 21) return { error: `Quedan ${fr.length} puntos: tienen que ser de 2 a 21.` };
    return { fr };
  }
  function vista() {
    $("#pManual").style.display = f.p.value === "manual" ? "contents" : "none";
    const r = calcular(), v = $("#pVista");
    v.className = 'aviso' + (r.error ? ' warn' : ' ok');
    v.textContent = r.error ? r.error : `${r.fr.length} puntos: ${r.fr.map(x => +(x * 100).toFixed(1)).join(' → ')} %` +
      (hayRango ? ` · ${r.fr.map(x => +(t.rango_min + x * alc).toFixed(3)).join(' → ')} bar` : '');
  }
  f.u.onchange = () => { const r = calcular(); if (!r.error) { const fr = f.espejo.checked ? r.fr.slice(0, Math.floor(r.fr.length / 2) + 1) : r.fr; f.v.value = aTexto(fr, f.u.value); } unidad = f.u.value; vista(); };
  f.p.onchange = f.v.oninput = f.espejo.onchange = vista;
  vista();
}

async function instalar(t, tipo) {
  const libres = await api(`api/sensores?libres=true&tipo=${tipo}`);
  dialogo(`Instalar ${tipo} en ${t.tag}`, `<div class="form">
      <label>Sensor registrado ${sel('s', [['', libres.length ? '— elegir —' : 'No hay sensores libres de este tipo'], ...libres.map(s => [s.id, `#${s.id} · ${sensorTxt(s.marca, s.modelo, s.serie)} · ${tipo === 'transmisor' ? rangoTxt(s.rango_min, s.rango_max) : 'disparo ' + s.punto_disparo + ' bar'}`])])}</label>
      <p class="sub">¿No está en la lista? <a href="javascript:void 0" id="lNuevo">Registrar un sensor nuevo</a> e instalarlo aquí.</p>
      <label>Motivo u observación<input name="m" maxlength="500"></label></div>`, {
    ok: 'Instalar', alGuardar: async fd => {
      if (!fd.get('s')) throw new Error('Elija un sensor.');
      await api('api/instalaciones', { json: { tid: t.tid, sensor_id: Number(fd.get('s')), motivo: fd.get('m') } }); toast('Sensor instalado.'); navegar();
    } });
  $('#lNuevo').onclick = () => { $('#dlg').close(); formSensor({ tipo }, async s => { await api('api/instalaciones', { json: { tid: t.tid, sensor_id: s.id, motivo: 'Registro inicial' } }); navegar(); }); };
}

/* ================= Presostatos (mapeo de candidatos) ================= */
async function presostatos(v, _, p) {
  const [lista, centrales] = await Promise.all([api('api/tags?clase=candidato&' + new URLSearchParams({ central: p.central || '', q: p.q || '' })), api('api/centrales')]);
  const rev = p.revision || 'sin_revisar';
  const filtro = { sin_revisar: t => t.es_presostato == null, si: t => t.es_presostato === 1, no: t => t.es_presostato === 0, todos: () => true }[rev] || (() => true);
  const filas = lista.filter(filtro);
  v.innerHTML = `<div class="cabecera"><h2>Presostatos</h2><span class="sub">${filas.length} de ${lista.length} candidatos</span></div>
    <div class="aviso">Candidatos: tags sin unidad con «PRES» en el nombre o la descripción. Un administrador los confirma aquí, o el técnico desde la Estación («Tags», columna «Tipo»); solo los presostatos confirmados se verifican.</div>
    <form class="filtros" id="fPres" onsubmit="event.preventDefault()">
      ${sel('central', [['', 'Todas las centrales'], ...centrales.map(c => [c.central, c.central])], p.central)}
      ${sel('revision', [['sin_revisar', 'Sin revisar'], ['si', 'Son presostato'], ['no', 'No son presostato'], ['todos', 'Todos']], rev)}
      <input name="q" placeholder="Buscar" value="${esc(p.q || '')}"></form>
    <table><thead><tr><th>Tag</th><th>Central</th><th>Descripción</th><th>Estado</th>${YO.admin ? '<th>¿Es presostato?</th>' : ''}</tr></thead>
    <tbody>${filas.map(t => `<tr><td><a href="#/tag/${encodeURIComponent(t.tid)}"><b>${esc(t.tag)}</b></a><div class="sub mono">${esc(t.tid)}</div></td>
      <td>${esc(t.central)} ${esc(t.unidad_gen || '')}</td><td>${esc(t.descripcion)}</td><td>${chipEst(t.estado_cp)}</td>
      ${YO.admin ? `<td class="fila"><button data-t="${esc(t.tid)}" data-v="true" ${t.es_presostato === 1 ? 'disabled' : ''}>Sí</button>
        <button data-t="${esc(t.tid)}" data-v="false" ${t.es_presostato === 0 ? 'disabled' : ''}>No</button>
        <button data-t="${esc(t.tid)}" data-v="tr" title="En campo es un transmisor 4-20 mA (11-12-2026)">Transmisor</button>
        ${t.es_presostato != null ? `<button data-t="${esc(t.tid)}" data-v="null" title="Volver a «sin revisar»">↺</button>` : ''}</td>` : ''}</tr>`).join('')
      || `<tr><td colspan="5" class="vacio">Nada que mostrar.</td></tr>`}</tbody></table>`;
  const f = $('#fPres'); f.querySelectorAll('select').forEach(s => s.onchange = () => filtrar('presostatos', f)); f.q.onchange = () => filtrar('presostatos', f);
  v.querySelectorAll('button[data-t]').forEach(b => b.onclick = async () => {
    b.disabled = true;
    try { await api(`api/tags/${encodeURIComponent(b.dataset.t)}/presostato`, { method: 'PUT', json: b.dataset.v === 'tr' ? { transmisor: true } : { es_presostato: JSON.parse(b.dataset.v) } }); b.closest('tr').remove(); }
    catch (x) { toast(x.message, true); b.disabled = false; }
  });
}

/* ================= Sensores ================= */
async function sensores(v, _, p) {
  const lista = await api('api/sensores?' + new URLSearchParams({ q: p.q || '', tipo: p.tipo || '' }));
  v.innerHTML = `<div class="cabecera"><h2>Sensores</h2>${YO.tecnico ? '<button class="primario" id="bNuevo">Registrar sensor</button>' : ''}</div>
    <form class="filtros" id="fSen" onsubmit="event.preventDefault()">
      ${sel('tipo', [['', 'Todos'], ['transmisor', 'Transmisores'], ['presostato', 'Presostatos']], p.tipo)}
      <input name="q" placeholder="Buscar serie, marca, modelo o tag" value="${esc(p.q || '')}"></form>
    <table><thead><tr><th>#</th><th>Tipo</th><th>Marca y modelo</th><th>Serie</th><th>Rango / disparo</th><th class="num">Tol.</th><th>Ajustable</th><th>Instalado en</th></tr></thead>
    <tbody>${lista.map(s => `<tr class="clic" onclick="irA('#/sensor/${s.id}')"><td>${s.id}</td><td>${esc(s.tipo)}</td><td>${esc([s.marca, s.modelo].filter(Boolean).join(' ') || '—')}</td>
      <td class="mono">${esc(s.serie || '—')}</td><td>${s.tipo === 'transmisor' ? rangoTxt(s.rango_min, s.rango_max) : `${fNum(s.punto_disparo, 2)} bar`}</td>
      <td class="num">${s.tipo === 'transmisor' ? (s.tolerancia_pct ?? s.exactitud_pct ?? '—') + ((s.tolerancia_pct ?? s.exactitud_pct) != null ? ' %' : '') : (s.tolerancia_disparo != null ? '± ' + s.tolerancia_disparo + ' bar' : '—')}</td>
      <td>${s.ajustable ? 'Sí' : 'No'}</td><td>${s.tid ? `${esc(s.tag)} <span class="sub">${esc(s.central)}</span>` : chip('sin_prueba', 'Libre')}</td></tr>`).join('')
      || '<tr><td colspan="8" class="vacio">No hay sensores registrados.</td></tr>'}</tbody></table>`;
  const f = $('#fSen'); f.tipo.onchange = f.q.onchange = () => filtrar('sensores', f);
  $('#bNuevo')?.addEventListener('click', () => formSensor({ tipo: 'transmisor' }, s => irA('#/sensor/' + s.id)));
}

async function sensor(v, [id]) {
  const d = await api('api/sensores/' + id); const s = d.sensor;
  v.innerHTML = `${volver('#/sensores', 'Sensores')}
    <div class="cabecera"><h2>Sensor #${s.id} · ${esc(s.tipo)}</h2>${YO.tecnico ? '<button id="bEditar">Editar</button>' : ''}</div>
    <div class="rejilla"><div class="tarjeta"><h3>Datos de placa y hoja técnica</h3><dl class="kv">
      <dt>Marca / modelo</dt><dd>${esc([s.marca, s.modelo].filter(Boolean).join(' ') || '—')}</dd><dt>Serie</dt><dd class="mono">${esc(s.serie || '—')}</dd>
      ${s.tipo === 'transmisor' ? `<dt>Rango técnico</dt><dd>${rangoTxt(s.rango_min, s.rango_max)}</dd><dt>Salida</dt><dd>${esc(s.salida)}</dd>
        <dt>Exactitud</dt><dd>${s.exactitud_pct != null ? s.exactitud_pct + ' %' : '—'}</dd><dt>Tolerancia de la prueba</dt><dd>${s.tolerancia_pct != null ? s.tolerancia_pct + ' %' : 'la exactitud'}</dd>
        <dt>Lazo 4-20 mA</dt><dd>${s.lazo_754 === 0 ? 'Fuente propia (el 754 solo mide)' : 'Lo alimenta el 754 (24 V)'}</dd>`
      : `<dt>Disparo</dt><dd>${fNum(s.punto_disparo, 2)} bar ${s.sube === 0 ? 'bajando' : 'subiendo'} ± ${s.tolerancia_disparo ?? '—'}</dd>
        <dt>Contacto</dt><dd>${s.normal_cerrado == null ? '—' : s.normal_cerrado ? 'Normalmente cerrado' : 'Normalmente abierto'}</dd>
        <dt>Banda muerta</dt><dd>${s.banda_min ?? '—'} a ${s.banda_max ?? '—'} bar</dd>${s.rango_min != null ? `<dt>Rango ajustable</dt><dd>${rangoTxt(s.rango_min, s.rango_max)}</dd>` : ''}`}
      <dt>Rango de operación</dt><dd>${rangoTxt(s.operacion_min, s.operacion_max)}</dd>
      <dt>Ajustable</dt><dd>${s.ajustable ? 'Sí (as-found y as-left)' : 'No (solo se verifica)'}</dd>
      <dt>Instalado en</dt><dd>${s.tid ? `<a href="#/tag/${encodeURIComponent(s.tid)}">${esc(s.tag)}</a> · ${esc(s.central)}` : 'Libre'}</dd>
      <dt>Notas</dt><dd>${esc(s.notas || '—')}</dd><dt>Registrado</dt><dd>${fFecha(s.creado)} · ${esc(s.creado_por)}</dd></dl></div></div>
    <div class="tarjeta"><h3>Pruebas</h3>${tablaPruebas(d.pruebas, true)}</div>
    <div class="tarjeta"><h3>Instalaciones</h3><table><thead><tr><th>Tag</th><th>Desde</th><th>Hasta</th></tr></thead><tbody>
      ${d.instalaciones.map(i => `<tr><td><a href="#/tag/${encodeURIComponent(i.tid)}">${esc(i.tag)}</a> <span class="sub">${esc(i.central)}</span></td><td>${fFecha(i.desde)}</td><td>${i.hasta ? fFecha(i.hasta) : chip('cumple', 'Instalado')}</td></tr>`).join('')
      || '<tr><td colspan="3" class="vacio">Nunca se instaló.</td></tr>'}</tbody></table></div>`;
  $('#bEditar')?.addEventListener('click', () => formSensor(s, () => navegar()));
}

function formSensor(s, despues) {
  const b = v => v === 1 || v === true;
  const f = dialogo(s.id ? `Editar sensor #${s.id}` : 'Registrar sensor', `<div class="form">
      <label class="obligatorio">Tipo ${sel('tipo', [['transmisor', 'Transmisor 4-20 mA'], ['presostato', 'Presostato']], s.tipo)}</label>
      <label>Marca<input name="marca" value="${esc(s.marca)}" maxlength="100"></label><label>Modelo<input name="modelo" value="${esc(s.modelo)}" maxlength="100"></label>
      <label>Serie<input name="serie" value="${esc(s.serie)}" maxlength="100"></label>
      <fieldset class="ancho" data-tipo="transmisor"><legend>Transmisor (de la placa y la hoja técnica)</legend>
        <label class="obligatorio">Rango técnico mínimo (bar)<input name="rango_min" inputmode="decimal" value="${s.rango_min ?? ''}"></label>
        <label class="obligatorio">Rango técnico máximo (bar)<input name="rango_max" inputmode="decimal" value="${s.rango_max ?? ''}"></label>
        <label>Exactitud (% del alcance)<input name="exactitud_pct" inputmode="decimal" value="${s.exactitud_pct ?? ''}"></label>
        <label>Tolerancia de la prueba (%)<input name="tolerancia_pct" inputmode="decimal" value="${s.tolerancia_pct ?? ''}" placeholder="vacía = la exactitud"></label>
        <label class="check ancho"><input type="checkbox" name="lazo_754" ${s.lazo_754 === 0 ? '' : 'checked'}> El 754 alimenta el lazo (24 V). Desmárquelo si el transmisor tiene su propia fuente: el 754 solo mide los mA.</label></fieldset>
      <fieldset class="ancho" data-tipo="presostato"><legend>Presostato</legend>
        <label class="obligatorio">Punto de disparo (bar)<input name="punto_disparo" inputmode="decimal" value="${s.punto_disparo ?? ''}"></label>
        <label>Dispara ${sel('sube', [['true', 'subiendo'], ['false', 'bajando']], s.sube === 0 ? 'false' : 'true')}</label>
        <label>Contacto ${sel('normal_cerrado', [['', '—'], ['true', 'Normalmente cerrado'], ['false', 'Normalmente abierto']], s.normal_cerrado == null ? '' : String(b(s.normal_cerrado)))}</label>
        <label>Tolerancia del disparo (± bar)<input name="tolerancia_disparo" inputmode="decimal" value="${s.tolerancia_disparo ?? ''}"></label>
        <label>Banda muerta mínima (bar)<input name="banda_min" inputmode="decimal" value="${s.banda_min ?? ''}"></label>
        <label>Banda muerta máxima (bar)<input name="banda_max" inputmode="decimal" value="${s.banda_max ?? ''}"></label>
        <label>Rango ajustable mín. (bar)<input name="rango_min_p" inputmode="decimal" value="${s.tipo === 'presostato' ? s.rango_min ?? '' : ''}"></label>
        <label>Rango ajustable máx. (bar)<input name="rango_max_p" inputmode="decimal" value="${s.tipo === 'presostato' ? s.rango_max ?? '' : ''}"></label></fieldset>
      <fieldset class="ancho"><legend>Rango de operación (donde trabaja en el sistema; solo se registra, la prueba usa el rango técnico)</legend>
        <label>Operación mínima (bar)<input name="operacion_min" inputmode="decimal" value="${s.operacion_min ?? ''}"></label>
        <label>Operación máxima (bar)<input name="operacion_max" inputmode="decimal" value="${s.operacion_max ?? ''}"></label></fieldset>
      <label class="check"><input type="checkbox" name="ajustable" ${b(s.ajustable) ? 'checked' : ''}> Ajustable (la prueba es as-found y, si se ajusta, as-left)</label>
      <label class="ancho">Notas<textarea name="notas" rows="2" maxlength="1000">${esc(s.notas)}</textarea></label></div>`, {
    alGuardar: async fd => {
      const o = fdObj(fd), tr = o.tipo === 'transmisor';
      const cuerpo = { tipo: o.tipo, marca: o.marca, modelo: o.modelo, serie: o.serie, ajustable: fd.get('ajustable') === 'on', notas: o.notas,
        rango_min: numO(tr ? o.rango_min : o.rango_min_p), rango_max: numO(tr ? o.rango_max : o.rango_max_p),
        operacion_min: numO(o.operacion_min), operacion_max: numO(o.operacion_max),
        lazo_754: tr ? fd.get('lazo_754') === 'on' : null,
        exactitud_pct: tr ? numO(o.exactitud_pct) : null, tolerancia_pct: tr ? numO(o.tolerancia_pct) : null,
        punto_disparo: tr ? null : numO(o.punto_disparo), sube: tr ? null : o.sube === 'true', normal_cerrado: tr || o.normal_cerrado === '' ? null : o.normal_cerrado === 'true',
        tolerancia_disparo: tr ? null : numO(o.tolerancia_disparo), banda_min: tr ? null : numO(o.banda_min), banda_max: tr ? null : numO(o.banda_max) };
      const r = await api(s.id ? 'api/sensores/' + s.id : 'api/sensores', { method: s.id ? 'PUT' : 'POST', json: cuerpo });
      toast('Sensor guardado.'); await despues?.(r);
    } });
  const ver = () => f.querySelectorAll('fieldset[data-tipo]').forEach(x => x.hidden = x.dataset.tipo !== f.tipo.value);
  f.tipo.onchange = ver; ver();
}

/* ================= Pruebas ================= */
function tablaPruebas(lista, conTag) {
  return `<table><thead><tr><th>Fecha</th>${conTag ? '<th>Tag</th>' : '<th>Sensor</th>'}<th>Fase</th><th>Resultado</th><th class="num">Error máx.</th><th class="num">Histéresis</th><th>Técnico</th><th>Estado</th></tr></thead>
    <tbody>${lista.map(p => `<tr class="clic" onclick="irA('#/prueba/${p.id}')"><td>${fFecha(p.inicio)}</td>
      <td>${conTag ? esc(p.tag_nombre || 'sin tag') : esc(sensorTxt(p.sensor_marca, p.sensor_modelo, p.sensor_serie))}</td><td>${esc(FASE[p.fase] || p.fase)}</td><td>${chipRes(p.resultado)}</td>
      <td class="num">${p.error_max_pct != null ? fSig(p.error_max_pct, 3) + ' %' : '—'}</td><td class="num">${p.histeresis_max_pct != null ? fNum(p.histeresis_max_pct, 3) + ' %' : '—'}</td>
      <td>${esc(p.tecnico_nombre || p.tecnico)}</td><td>${chipPr(p)}${p.simulada ? ' ' + chip('simulada', 'Simulada') : ''}</td></tr>`).join('')
      || `<tr><td colspan="8" class="vacio">Sin pruebas.</td></tr>`}</tbody></table>`;
}
async function pruebas(v, _, p) {
  const [todas, rondasL] = await Promise.all([
    api('api/pruebas?' + new URLSearchParams(Object.entries({ estado: p.estado, tipo: p.tipo, simuladas: p.simuladas, central: p.central, ronda_id: p.ronda_id, limite: '2000' }).filter(([, x]) => x))),
    api('api/rondas?cerradas=true').catch(() => [])]);
  // 14-12-2026: filtros por central, unidad y ronda; el historial agrupado por ronda y unidad está en la pestaña Rondas.
  const lista = todas.filter(x => !p.unidad || (p.unidad === 'sin' ? !x.tag_unidad : x.tag_unidad === p.unidad));
  const centralesP = [...new Set([...rondasL.map(r => r.central), ...todas.map(x => x.central)].filter(Boolean))].sort();
  const unidades = [...new Set(todas.map(x => x.tag_unidad).filter(Boolean))].sort((a, b) => (a === 'COM') - (b === 'COM') || a.localeCompare(b));
  v.innerHTML = `<div class="cabecera"><h2>Pruebas</h2><span class="sub">${lista.length} · el historial por ronda y unidad está en <a href="#/rondas">Rondas</a></span></div>
    <form class="filtros" id="fPr" onsubmit="event.preventDefault()">
      ${sel('central', [['', 'Todas las centrales'], ...centralesP.map(c => [c, c])], p.central)}
      ${sel('unidad', [['', 'Todas las unidades'], ...unidades.map(u => [u, HistorialRondas.NOMBRE_U(u)]), ['sin', 'Sin unidad / libres']], p.unidad)}
      ${sel('ronda_id', [['', 'Todas las rondas'], ['0', 'Fuera de ronda'], ...rondasL.filter(r => !p.central || r.central === p.central).map(r => [String(r.id), r.nombre])], p.ronda_id)}
      ${sel('estado', [['', 'Todas'], ['recibida', 'Por aprobar'], ['aprobada', 'Aprobadas'], ['rechazada', 'Rechazadas'], ['simulada', 'Simuladas'], ['anulada', 'Anuladas']], p.estado)}
      ${sel('tipo', [['', 'Transmisores y presostatos'], ['transmisor', 'Transmisores'], ['presostato', 'Presostatos']], p.tipo)}
      <label class="check"><input type="checkbox" name="simuladas" value="true" ${p.simuladas ? 'checked' : ''}> Incluir simuladas</label></form>
    ${tablaPruebas(lista, true)}
    <p class="sub">Las pruebas llegan desde la Estación (banco de presión con el Fluke 754), con su huella SHA-256.</p>`;
  const f = $('#fPr'); f.querySelectorAll('select, input').forEach(x => x.onchange = () => filtrar('pruebas', f));
}
/* ---------- Recorrer pruebas (como en temperatura) ----------
   Al abrir una prueba desde una tabla se guarda la lista de esa tabla: ‹ › y las flechas del teclado pasan a la anterior
   o la siguiente. Si se llegó por un enlace directo, recorre las de su ronda. */
const idPruebaFila = tr => (tr.dataset.ir || tr.getAttribute('onclick') || '').match(/#\/prueba\/([^'"&?]+)/)?.[1];
document.addEventListener('click', ev => {
  const tr = ev.target.closest?.('tr'); const id = tr && idPruebaFila(tr); if (!id) return;
  const ids = [...new Set([...tr.closest('table').querySelectorAll('tr')].map(idPruebaFila).filter(Boolean))];
  sessionStorage.setItem('cp.listaPruebas', JSON.stringify(ids));
}, true);
async function vecinosPrueba(p) {
  let ids; try { ids = JSON.parse(sessionStorage.getItem('cp.listaPruebas') || '[]'); } catch { ids = []; }
  if (!ids.includes(p.id) && p.ronda_id) {
    ids = (await api(`api/pruebas?ronda_id=${p.ronda_id}&simuladas=true&limite=2000`).catch(() => [])).map(x => x.id);
    sessionStorage.setItem('cp.listaPruebas', JSON.stringify(ids));
  }
  const i = ids.indexOf(p.id);
  return i < 0 || ids.length < 2 ? null : { i, n: ids.length, ant: ids[i - 1], sig: ids[i + 1] };
}
// Cambia de prueba sin agregar un paso al historial: «← Pruebas» sigue volviendo a la lista.
function irAPrueba(pid) { if (pid) location.replace('#/prueba/' + pid); }
document.addEventListener('keydown', e => {
  if ((e.key !== 'ArrowLeft' && e.key !== 'ArrowRight') || e.defaultPrevented || e.altKey || e.ctrlKey || e.metaKey || e.shiftKey) return;
  if (document.querySelector('dialog[open]') || e.target.matches?.('textarea, input, select, [contenteditable]')) return;
  const b = document.getElementById(e.key === 'ArrowLeft' ? 'btnPruebaAnt' : 'btnPruebaSig');
  if (b && !b.disabled) { e.preventDefault(); b.click(); }
});
// El informe va dentro de la página: sin su barra propia y con la altura de su contenido.
function ajustarInforme(fr) {
  try {
    const doc = fr.contentDocument; doc.querySelector('.icp-barra')?.remove();
    doc.addEventListener('keydown', e => { if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') document.dispatchEvent(new KeyboardEvent('keydown', { key: e.key })); });
    doc.documentElement.style.overflow = 'hidden';
    const alto = () => { fr.style.height = (doc.documentElement.scrollHeight + 4) + 'px'; };
    alto(); new ResizeObserver(alto).observe(doc.body); doc.querySelectorAll('img').forEach(i => i.addEventListener('load', alto));
  } catch { /* si no se puede leer, queda con la altura fija */ }
}

/* Esc = volver (como en temperatura): hace lo mismo que «← …». Con un diálogo abierto, Esc solo lo cierra; en un campo, solo sale del campo. */
document.addEventListener('keydown', e => {
  if (e.key !== 'Escape' || e.defaultPrevented || e.isComposing || document.querySelector('dialog[open]')) return;
  if (e.target.matches?.('textarea, input:not([type=checkbox]):not([type=radio])')) { e.target.blur(); return; }
  const b = document.querySelector('.migas .volver');
  if (b) { e.preventDefault(); b.click(); }
});

/* ---------- Fotos: girar 90° a la derecha y reducir (en el navegador, sin librerías) ---------- */
async function imagenDe(src) {
  const img = new Image(); img.src = src; await img.decode(); return img;
}
async function girarFoto(src) {
  const img = await imagenDe(src), c = document.createElement('canvas');
  c.width = img.naturalHeight; c.height = img.naturalWidth;
  const g = c.getContext('2d'); g.translate(c.width, 0); g.rotate(Math.PI / 2); g.drawImage(img, 0, 0);
  return c.toDataURL('image/jpeg', 0.9);
}
// Foto nueva desde un archivo: máx. 1600 px y, si viene vertical, se pone horizontal (decisión del usuario, 15-12-2026).
async function leerFotoHorizontal(archivo) {
  const bmp = await createImageBitmap(archivo), vertical = bmp.height > bmp.width * 1.15;
  const k = Math.min(1, 1600 / Math.max(bmp.width, bmp.height)), w = Math.round(bmp.width * k), h = Math.round(bmp.height * k);
  const c = document.createElement('canvas'); c.width = vertical ? h : w; c.height = vertical ? w : h;
  const g = c.getContext('2d'); if (vertical) { g.translate(c.width, 0); g.rotate(Math.PI / 2); } g.drawImage(bmp, 0, 0, w, h);
  return c.toDataURL('image/jpeg', 0.85);
}

/* ---------- Corregir, anular y restaurar una prueba (15-12-2026, solo administradores) ----------
   Se puede cambiar el tag (de la misma ronda), marca/modelo/serie del sensor, las observaciones y las fotos. Lo medido no cambia. */
async function corregirPrueba(d) {
  const p = d.prueba, s = d.sensor || {}, ficha = d.ficha || {};
  const tags = p.ronda_id ? (await api('api/rondas/' + p.ronda_id).catch(() => ({ tags: [] }))).tags || []
    : (await api('api/tags?' + new URLSearchParams({ central: p.central || '' })).catch(() => []));
  const opcTags = [...new Map(tags.filter(t => t.tid).map(t => [t.tid, t])).values()].sort((a, b) => String(a.tag).localeCompare(String(b.tag)));
  if (p.tid && !opcTags.some(t => t.tid === p.tid)) opcTags.unshift({ tid: p.tid, tag: p.tag_nombre });
  const st = { fotos: (d.fotos || []).map(x => ({ n: x.n, src: `api/pruebas/${p.id}/fotos/${x.n}`, accion: null, datos: null })), nuevas: [] };
  const f = dialogo('Corregir la prueba', `<div class="form">
      <label class="obligatorio ancho">Motivo de la corrección<input name="motivo" minlength="5" maxlength="1000" required placeholder="Qué estaba mal y por qué se corrige"></label>
      <label class="ancho">Tag ${p.ronda_id ? '<span class="sub">(solo tags de la misma ronda: la ronda no se cambia)</span>' : ''}
        <select name="tid">${opcTags.map(t => `<option value="${esc(t.tid)}" ${t.tid === p.tid ? 'selected' : ''}>${esc(t.tag || t.tid)}</option>`).join('')}</select></label>
      <label>Marca del sensor<input name="marca" value="${esc(s.marca || '')}" maxlength="100"></label>
      <label>Modelo<input name="modelo" value="${esc(s.modelo || '')}" maxlength="100"></label>
      <label>Serie<input name="serie" value="${esc(s.serie || '')}" maxlength="100"></label>
      <label class="ancho">Observaciones del sensor (ficha)<textarea name="obsficha" rows="3" maxlength="2000">${esc(ficha.observaciones || '')}</textarea></label>
      <label class="ancho">Observaciones del técnico<textarea name="notas" rows="2" maxlength="2000">${esc(d.notas || '')}</textarea></label>
      <div class="ancho"><b>Fotos</b> <span class="sub">la foto anterior queda guardada; las nuevas verticales se ponen horizontales</span><div class="fotos-corr" id="cpFotos"></div>
        <div class="acciones" style="justify-content:flex-start"><button type="button" id="cpAgregar">Agregar fotos…</button><input type="file" id="cpArchivo" accept="image/*" multiple hidden></div></div>
      <p class="sub ancho">Lo medido y el resultado no cambian. ${p.estado === 'aprobada' ? 'La prueba sigue aprobada; el informe sale como revisión nueva.' : ''} El cambio queda en la bitácora.</p></div>`,
    { ok: 'Guardar corrección', ancho: '760px', alGuardar: async fd => {
      const cuerpo = { motivo: fd.get('motivo') };
      if (fd.get('tid') && fd.get('tid') !== p.tid) cuerpo.tid = fd.get('tid');
      const sen = {}; for (const k of ['marca', 'modelo', 'serie']) if ((fd.get(k) || '').trim() !== (s[k] || '')) sen[k] = fd.get(k).trim();
      if (Object.keys(sen).length) cuerpo.sensor = sen;
      if ((fd.get('obsficha') || '').trim() !== (ficha.observaciones || '')) cuerpo.observaciones_ficha = fd.get('obsficha');
      if ((fd.get('notas') || '').trim() !== (d.notas || '')) cuerpo.notas = fd.get('notas');
      const cf = st.fotos.filter(x => x.accion).map(x => ({ n: x.n, accion: x.accion, datos: x.datos }));
      if (cf.length) cuerpo.cambios_fotos = cf;
      if (st.nuevas.length) cuerpo.fotos_nuevas = st.nuevas;
      if (Object.keys(cuerpo).length === 1) throw new Error('No cambió nada: corrija algún dato antes de guardar.');
      const r = await api(`api/pruebas/${p.id}/corregir`, { json: cuerpo });
      toast(`Prueba corregida (revisión ${r.rev}).`); navegar();
    } });
  const pintar = () => {
    f.querySelector('#cpFotos').innerHTML = st.fotos.map((x, i) => `<span class="foto-nueva${x.accion === 'quitar' ? ' quitada' : ''}"><img src="${x.datos || x.src}" alt="Foto ${x.n}">
        <span class="foto-acc"><button type="button" data-girar="${i}" title="Girar 90° a la derecha">↻</button><button type="button" data-cambiar="${i}" title="Reemplazar por otra imagen">Cambiar</button>
        <button type="button" data-quitar="${i}" title="${x.accion === 'quitar' ? 'Volver a ponerla' : 'Quitar del informe'}">${x.accion === 'quitar' ? 'Deshacer' : '✕'}</button></span></span>`).join('')
      + st.nuevas.map((u, i) => `<span class="foto-nueva"><img src="${u}" alt="Foto nueva ${i + 1}"><span class="foto-acc"><span class="sub">nueva</span><button type="button" data-qnueva="${i}" title="Quitar">✕</button></span></span>`).join('')
      || '<span class="tenue">Sin fotos.</span>';
  };
  const elegir = () => new Promise(res => { const i = document.createElement('input'); i.type = 'file'; i.accept = 'image/*'; i.onchange = () => res(i.files[0]); i.click(); });
  f.querySelector('#cpFotos').onclick = async ev => {
    const b = ev.target.closest('button'); if (!b) return;
    try {
      if (b.dataset.girar) { const x = st.fotos[+b.dataset.girar]; x.datos = await girarFoto(x.datos || x.src); x.accion = x.accion === 'reemplazar' ? 'reemplazar' : 'girar'; }
      if (b.dataset.cambiar) { const a = await elegir(); if (a) { const x = st.fotos[+b.dataset.cambiar]; x.datos = await leerFotoHorizontal(a); x.accion = 'reemplazar'; } }
      if (b.dataset.quitar) { const x = st.fotos[+b.dataset.quitar]; x.accion = x.accion === 'quitar' ? null : 'quitar'; if (!x.accion) x.datos = null; }
      if (b.dataset.qnueva) st.nuevas.splice(+b.dataset.qnueva, 1);
      pintar();
    } catch (e) { toast('No se pudo procesar la imagen: ' + e.message, true); }
  };
  f.querySelector('#cpAgregar').onclick = () => f.querySelector('#cpArchivo').click();
  f.querySelector('#cpArchivo').onchange = async e => {
    for (const a of e.target.files) { if (st.nuevas.length >= 3) { toast('Máximo 3 fotos nuevas por corrección.', true); break; } try { st.nuevas.push(await leerFotoHorizontal(a)); } catch { toast('No se pudo leer la imagen.', true); } }
    e.target.value = ''; pintar();
  };
  pintar();
}
function anularPrueba(p) {
  dialogo('Anular la prueba', `<div class="aviso warn">La prueba <b>no se borra</b>: sale de las listas, de la ronda y de los informes, y queda guardada con su motivo. Se puede restaurar.</div>
    <label class="obligatorio">Motivo de la anulación<textarea name="m" rows="4" minlength="5" maxlength="1000" required></textarea></label>`,
    { ok: 'Anular', ancho: '560px', alGuardar: async fd => { await api(`api/pruebas/${p.id}/anular`, { json: { motivo: fd.get('m') } }); toast('Prueba anulada.'); navegar(); } });
}
async function restaurarPrueba(p) {
  if (!confirm(`¿Restaurar la prueba? Vuelve a quedar ${EST_PR[p.estado_previo] || p.estado_previo || 'por aprobar'}.`)) return;
  await api(`api/pruebas/${p.id}/restaurar`, { method: 'POST' }).then(() => { toast('Prueba restaurada.'); navegar(); }, e => toast(e.message, true));
}

async function prueba(v, [id]) {
  const d = await api('api/pruebas/' + id); const p = d.prueba, s = d.sensor || {};
  // Descartes del mismo tag en los 30 días anteriores: el ingeniero ve si hubo intentos no enviados antes de esta prueba.
  const previos = p.tid ? await api('api/descartes?' + new URLSearchParams({ tid: p.tid, hasta: p.inicio, dias: 30 })).catch(() => []) : [];
  const revisable = YO.admin && (p.estado === 'recibida' || (p.estado === 'simulada' && YO.aprobar_simuladas));
  const ps = d.presostato;
  const nav = await vecinosPrueba(p);
  // 15-12-2026: como en temperatura, la prueba se abre mostrando el informe (lo mismo que el PDF) y se recorre con ‹ ›.
  v.innerHTML = `${volver('#/pruebas', 'Pruebas')}
    <div class="cabecera"><h2>Prueba de ${esc(p.tipo)} · ${esc(p.tag_nombre || 'sin tag')}</h2>${chipRes(p.resultado)} ${chipPr(p)}${p.simulada ? ' ' + chip('simulada', 'Simulada') : ''}
      ${nav ? `<span class="nav-pruebas"><button type="button" id="btnPruebaAnt" ${nav.ant ? '' : 'disabled'} title="Prueba anterior de la lista (tecla ←)" aria-label="Prueba anterior">‹</button>
        <span class="sub">${nav.i + 1} de ${nav.n}</span><button type="button" id="btnPruebaSig" ${nav.sig ? '' : 'disabled'} title="Prueba siguiente de la lista (tecla →)" aria-label="Prueba siguiente">›</button></span>` : ''}
      <span class="fila"><a class="primario btn-informe" href="api/pruebas/${p.id}/informe.pdf?descargar=true">Descargar PDF</a></span></div>
    ${previos.length ? `<div class="aviso warn">Antes de esta prueba se descartaron <b>${previos.length} prueba(s) de este tag</b> en los 30 días previos: ver «Descartes» en los datos de la prueba, abajo.</div>` : ''}
    ${p.estado === 'anulada' ? `<div class="aviso err"><b>Prueba anulada</b> por ${esc(p.anulada_por || '')} el ${fFecha(p.anulada_el)} (estaba ${esc(EST_PR[p.estado_previo] || p.estado_previo || '')}). Motivo: ${esc(p.motivo_anulacion || '')}. No aparece en listas, rondas ni informes.</div>` : ''}
    ${YO.admin ? `<div class="acciones">${p.estado === 'anulada' ? '<button id="bRestaurar">Restaurar</button>' : `${revisable ? '<button class="ok" id="bAprobar">Aprobar</button>' : ''}${revisable || p.estado === 'aprobada' ? `<button class="peligro" id="bRechazar"${p.estado === 'aprobada' ? ' title="La prueba ya está aprobada: al rechazarla sale del informe general de su ronda"' : ''}>Rechazar</button>` : ''}
      <button id="bObs">${p.observaciones ? 'Editar observaciones' : 'Agregar observaciones'}</button><button id="bCorregir" title="Tag, sensor, observaciones y fotos (lo medido no cambia)">Corregir</button><button class="peligro" id="bAnular" title="La prueba no se borra: queda guardada y se puede restaurar">Anular</button>`}</div>` : ''}
    <iframe class="informe-marco" src="api/pruebas/${p.id}/informe" title="Informe de la prueba" onload="ajustarInforme(this)"></iframe>
    <details class="datos-prueba"><summary><b>Datos de la prueba</b> <span class="sub">puntos, ficha, patrones, huella y envíos</span></summary>
    <div class="rejilla"><div class="tarjeta"><h3>Datos</h3><dl class="kv">
      <dt>Fase</dt><dd>${esc(FASE[p.fase] || p.fase)}</dd><dt>Inicio</dt><dd>${fFecha(p.inicio)}</dd><dt>Fin</dt><dd>${fFecha(p.fin)}</dd>
      <dt>Tag</dt><dd>${p.tid ? `<a href="#/tag/${encodeURIComponent(p.tid)}">${esc(p.tag_nombre)}</a> · ${esc(p.central)}` : '—'}</dd>
      <dt>Sensor</dt><dd><a href="#/sensor/${p.sensor_id}">${esc(sensorTxt(s.marca, s.modelo, s.serie))}</a>${s.tipo === 'transmisor' ? ' · ' + rangoTxt(s.rango_min, s.rango_max) : ''}</dd>
      <dt>Ronda</dt><dd>${p.ronda_id ? `<a href="#/ronda/${p.ronda_id}">${esc(p.ronda_nombre || '#' + p.ronda_id)}</a>${p.ronda_auto ? ' <span class="sub">(por fecha)</span>' : ''}` : p.fuera_ronda ? `<b>Fuera de ronda</b>: ${esc(p.motivo_fuera_ronda || '')}` : '—'}</dd>
      <dt>Técnico</dt><dd>${esc(p.tecnico_nombre || p.tecnico)} · ${esc(p.estacion || '')}</dd>
      <dt>Patrones</dt><dd>${(d.patrones || []).map(x => `${esc(TIPO_PAT[x.tipo] || x.tipo)} ${esc(x.serie)} (vence ${fDia(x.vence)})`).join('<br>') || '—'}</dd>
      <dt>Huella SHA-256</dt><dd class="mono" style="word-break:break-all">${esc(p.hash)}</dd>
      ${p.revisor ? `<dt>Revisión</dt><dd>${esc(p.revisor_nombre || p.revisor)} · ${fFecha(p.revisada)}</dd>` : ''}
      ${p.observaciones || YO.admin ? `<dt>Observaciones del ingeniero</dt><dd style="white-space:pre-wrap">${p.observaciones ? esc(p.observaciones) : '<span class="sub">Sin observaciones.</span>'}</dd>` : ''}
      ${d.notas ? `<dt>Notas</dt><dd>${esc(d.notas)}</dd>` : ''}</dl>
      ${YO.admin ? `<p class="sub"><a href="api/pruebas/${p.id}/original">Descargar el envío original (JSON)</a></p>` : ''}</div>
    ${d.ficha ? `<div class="tarjeta"><h3>Ficha</h3><p>${esc(d.ficha.observaciones || 'Sin observaciones.')}</p>
      <div class="fila">${(d.fotos || []).map(f => `<a href="api/pruebas/${p.id}/fotos/${f.n}" target="_blank"><img src="api/pruebas/${p.id}/fotos/${f.n}" alt="Foto ${f.n}" style="max-height:120px"></a>`).join('')}</div></div>` : ''}</div>
    ${p.tipo === 'transmisor' ? `<div class="tarjeta"><h3>Puntos</h3><table><thead><tr><th class="num">#</th><th>Sentido</th><th class="num">Nominal</th><th class="num">Presión (bar)</th>
      <th class="num">Salida esperada (mA)</th><th class="num">Salida (mA)</th><th class="num">Error (% alcance)</th><th class="num">Error (bar)</th><th class="num">Tol.</th><th></th></tr></thead>
      <tbody>${d.puntos.map(x => `<tr><td class="num">${x.n}</td><td>${x.sentido === 'baja' ? '↓ baja' : '↑ sube'}</td><td class="num">${fNum(x.nominal_pct, 1)} %</td>
        <td class="num">${fNum(x.presion, 4)}</td><td class="num">${fNum(x.salida_esperada, 4)}</td><td class="num">${fNum(x.salida, 4)}</td>
        <td class="num">${fSig(x.error_pct, 3)}</td><td class="num">${fSig(x.error_unid, 4)}</td><td class="num">${x.tolerancia_pct != null ? '± ' + x.tolerancia_pct : '—'}</td>
        <td>${x.cumple == null ? '' : x.cumple ? chip('cumple', 'Cumple') : chip('no_cumple', 'No cumple')}</td></tr>`).join('')}</tbody></table>
      <p class="sub">Error máximo ${p.error_max_pct != null ? fSig(p.error_max_pct, 3) + ' %' : '—'} · histéresis máxima ${p.histeresis_max_pct != null ? fNum(p.histeresis_max_pct, 3) + ' %' : '—'} del alcance.</p></div>`
    : ps ? `<div class="tarjeta"><h3>Presostato</h3><dl class="kv">
      <dt>Punto de disparo</dt><dd>${fNum(ps.punto_disparo, 3)} bar ${ps.sube === 0 ? '(bajando)' : '(subiendo)'} ± ${ps.tolerancia ?? '—'}</dd>
      <dt>Disparo medido</dt><dd>${fNum(ps.disparo, 4)} bar · error ${fSig(ps.error_disparo, 4)} bar ${ps.cumple_disparo == null ? '' : ps.cumple_disparo ? chip('cumple', 'Cumple') : chip('no_cumple', 'No cumple')}</dd>
      <dt>Reposición</dt><dd>${fNum(ps.reposicion, 4)} bar</dd>
      <dt>Banda muerta</dt><dd>${fNum(ps.banda_muerta, 4)} bar (admitida ${ps.banda_min ?? '—'} a ${ps.banda_max ?? '—'}) ${ps.cumple_banda == null ? '' : ps.cumple_banda ? chip('cumple', 'Cumple') : chip('no_cumple', 'No cumple')}</dd></dl></div>` : ''}
    ${previos.length ? `<div class="tarjeta"><h3>Descartes del mismo tag en los 30 días anteriores</h3><div class="aviso warn">Antes de esta prueba se hicieron ${previos.length} prueba(s) de este tag que el técnico descartó (no se enviaron).</div>${tablaDescartes(previos)}</div>` : ""}
    <div class="tarjeta"><h3>Envíos</h3><table><thead><tr><th>Recibido</th><th>Cuenta</th><th class="num">Bytes</th><th>Resultado</th></tr></thead><tbody>
      ${d.envios.map(e => `<tr><td>${fFecha(e.recibido)}</td><td>${esc(e.cuenta)}</td><td class="num">${e.bytes}</td><td>${esc(e.resultado)}</td></tr>`).join('')}</tbody></table></div></details>`;
  if (nav) { $("#btnPruebaAnt").onclick = () => irAPrueba(nav.ant); $("#btnPruebaSig").onclick = () => irAPrueba(nav.sig); }
  const revisar = (decision, obs) => api(`api/pruebas/${p.id}/revisar`, { json: { decision, observaciones: obs } }).then(() => { toast(decision === 'aprobada' ? 'Prueba aprobada.' : 'Prueba rechazada.'); navegar(); });
  // Al aprobar o rechazar, el cuadro trae las observaciones ya escritas para no perderlas.
  const obsPrev = esc(p.observaciones || '');
  // 14-12-2026: para aprobar, el comentario del ingeniero es obligatorio (sale en el informe, en «Revisión del ingeniero»).
  // Si no hay nada escrito, el cuadro trae «Aprobado sin observaciones.» (se puede cambiar); el botón lo vuelve a poner.
  $('#bAprobar')?.addEventListener('click', () => {
    const f = dialogo('Aprobar la prueba', `<label class="obligatorio">Comentario del ingeniero<textarea name="o" rows="6" minlength="3" maxlength="2000" required>${obsPrev || SIN_OBS}</textarea></label>
      <p class="sub">Obligatorio para aprobar. Aparece en el informe, en «Revisión del ingeniero». <button type="button" id="bSinObs">${SIN_OBS}</button></p>`,
      { ok: 'Aprobar', ancho: '640px', alGuardar: fd => revisar('aprobada', fd.get('o')) });
    f.querySelector('#bSinObs').onclick = () => { f.o.value = SIN_OBS; f.o.focus(); };
  });
  $("#bRechazar")?.addEventListener("click", () => dialogo("Rechazar la prueba", `${p.estado === "aprobada" ? `<div class="aviso warn">La prueba <b>ya está aprobada</b>. Al rechazarla sale del informe general de su ronda y el tag vuelve a quedar pendiente.</div>` : ""}<label class="obligatorio">Motivo<textarea name="o" rows="5" required>${p.estado === "aprobada" ? "" : obsPrev}</textarea></label>`, { ok: "Rechazar", alGuardar: fd => revisar("rechazada", fd.get("o")) }));
  $("#bCorregir")?.addEventListener("click", () => corregirPrueba(d).catch(e => toast(e.message, true)));
  $("#bAnular")?.addEventListener("click", () => anularPrueba(p));
  $("#bRestaurar")?.addEventListener("click", () => restaurarPrueba(p));
  $('#bObs')?.addEventListener('click', () => dialogo('Observaciones del ingeniero',
    `<label>Observaciones<textarea name="o" rows="8" maxlength="2000">${obsPrev}</textarea></label><p class="sub">Aparecen en el informe, en «Revisión del ingeniero». No cambian lo medido ni el resultado; el cambio queda en la bitácora.</p>`,
    { ok: 'Guardar', ancho: '640px', alGuardar: async fd => { await api(`api/pruebas/${p.id}/observaciones`, { method: 'PUT', json: { observaciones: fd.get('o') } }); toast('Observaciones guardadas.'); navegar(); } }));
}

/* ================= Plantillas ================= */
async function plantillas(v) {
  const lista = await api('api/plantillas');
  v.innerHTML = `<div class="cabecera"><h2>Plantillas de puntos</h2>${YO.admin ? '<button class="primario" id="bNueva">Nueva plantilla</button>' : ''}</div>
    <div class="aviso">Puntos en % del rango del sensor, en el orden de la prueba (suben y bajan). Cada tag usa la de por defecto salvo que se le asigne otra.</div>
    <table><thead><tr><th>Nombre</th><th>Puntos</th><th class="num">Tags</th><th>Estado</th>${YO.admin ? '<th></th>' : ''}</tr></thead>
    <tbody>${lista.map(x => `<tr><td><b>${esc(x.nombre)}</b></td><td class="mono">${x.puntos.map(y => +(y * 100).toFixed(2)).join(' → ')} %</td><td class="num">${x.tags}</td>
      <td>${x.por_defecto ? chip('cumple', 'Por defecto') : x.activo ? chip('info', 'Activa') : chip('no_aplica', 'Inactiva')}</td>
      ${YO.admin ? `<td><button data-id="${x.id}">Editar</button></td>` : ''}</tr>`).join('')}</tbody></table>`;
  const form = (x = {}) => dialogo(x.id ? 'Editar plantilla' : 'Nueva plantilla', `<div class="form">
      <label class="obligatorio ancho">Nombre<input name="n" value="${esc(x.nombre)}" maxlength="100" required></label>
      <label class="obligatorio ancho">Puntos en % (separados por guion o espacio)<input name="p" value="${x.puntos ? x.puntos.map(y => +(y * 100).toFixed(2)).join('-') : '0-25-50-75-100-75-50-25-0'}" required></label>
      <label class="check"><input type="checkbox" name="d" ${x.por_defecto ? 'checked disabled' : ''}> Por defecto</label>
      ${x.id ? `<label class="check"><input type="checkbox" name="a" ${x.activo !== 0 ? 'checked' : ''}> Activa</label>` : ''}</div>`, {
    alGuardar: async fd => {
      const puntos = String(fd.get('p')).split(/[\s;\-–]+/).filter(Boolean).map(y => numO(y) / 100);
      if (puntos.some(y => !isFinite(y))) throw new Error('Hay un punto que no es un número.');
      await api(x.id ? 'api/plantillas/' + x.id : 'api/plantillas', { method: x.id ? 'PUT' : 'POST',
        json: { nombre: fd.get('n'), puntos, por_defecto: fd.get('d') === 'on' || !!x.por_defecto, activo: x.id ? fd.get('a') === 'on' : true } });
      navegar();
    } });
  $('#bNueva')?.addEventListener('click', () => form());
  v.querySelectorAll('button[data-id]').forEach(b => b.onclick = () => form(lista.find(x => x.id === Number(b.dataset.id))));
}

/* ================= Patrones ================= */
async function patrones(v) {
  const lista = await api('api/patrones');
  v.innerHTML = `<div class="cabecera"><h2>Patrones</h2>${YO.admin ? '<button class="primario" id="bNuevo">Registrar patrón</button>' : ''}</div>
    <div class="aviso">Calibradores (Fluke 754), módulos de presión 750P, bombas y manómetros, con su certificado. Una prueba real no se acepta con un patrón vencido.</div>
    <table><thead><tr><th>Tipo</th><th>Marca y modelo</th><th>Serie</th><th>Rango</th><th>Certificado</th><th>Vence</th><th>Estado</th>${YO.admin ? '<th></th>' : ''}</tr></thead>
    <tbody>${lista.map(x => `<tr ${x.activo ? '' : 'class="tenue"'}><td>${esc(TIPO_PAT[x.tipo] || x.tipo)}</td><td>${esc([x.marca, x.modelo].filter(Boolean).join(' '))}</td><td class="mono">${esc(x.serie)}</td>
      <td>${x.rango_min != null ? `${+x.rango_min}–${+x.rango_max} ${esc(x.unidad || '')}` : '—'}</td><td>${esc(x.certificado || '—')}<div class="sub">${esc(x.laboratorio || '')}</div></td>
      <td>${fDia(x.vence)}</td><td>${x.activo ? chip(...EST_PAT[x.estado]) : chip('no_aplica', 'Inactivo')}</td>${YO.admin ? `<td><button data-id="${x.id}">Editar</button></td>` : ''}</tr>`).join('')
      || '<tr><td colspan="8" class="vacio">Todavía no hay patrones (inventario pendiente).</td></tr>'}</tbody></table>`;
  const form = (x = { tipo: 'modulo_presion', unidad: 'bar', activo: 1 }) => dialogo(x.id ? 'Editar patrón' : 'Registrar patrón', `<div class="form">
      <label class="obligatorio">Tipo ${sel('tipo', Object.entries(TIPO_PAT), x.tipo)}</label>
      <label>Marca<input name="marca" value="${esc(x.marca)}"></label><label>Modelo<input name="modelo" value="${esc(x.modelo)}"></label>
      <label class="obligatorio">Serie<input name="serie" value="${esc(x.serie)}" required></label>
      <label>Rango mín.<input name="rango_min" inputmode="decimal" value="${x.rango_min ?? ''}"></label><label>Rango máx.<input name="rango_max" inputmode="decimal" value="${x.rango_max ?? ''}"></label>
      <label>Unidad<input name="unidad" value="${esc(x.unidad)}" maxlength="10"></label><label>Exactitud<input name="exactitud" value="${esc(x.exactitud)}" placeholder="p. ej. 0,025 % FS"></label>
      <label>Certificado<input name="certificado" value="${esc(x.certificado)}"></label><label>Laboratorio<input name="laboratorio" value="${esc(x.laboratorio)}"></label>
      <label>Fecha de calibración<input type="date" name="fecha_cal" value="${esc(x.fecha_cal)}"></label><label>Vence<input type="date" name="vence" value="${esc(x.vence)}"></label>
      <label class="ancho">Descripción<input name="descripcion" value="${esc(x.descripcion)}"></label>
      <label class="check"><input type="checkbox" name="activo" ${x.activo ? 'checked' : ''}> Activo</label>
      <label class="ancho">Notas<textarea name="notas" rows="2">${esc(x.notas)}</textarea></label></div>`, {
    alGuardar: async fd => {
      const o = fdObj(fd);
      await api(x.id ? 'api/patrones/' + x.id : 'api/patrones', { method: x.id ? 'PUT' : 'POST',
        json: { ...o, rango_min: numO(o.rango_min), rango_max: numO(o.rango_max), activo: fd.get('activo') === 'on', fecha_cal: o.fecha_cal || null, vence: o.vence || null } });
      navegar();
    } });
  $('#bNuevo')?.addEventListener('click', () => form());
  v.querySelectorAll('button[data-id]').forEach(b => b.onclick = () => form(lista.find(x => x.id === Number(b.dataset.id))));
}

/* ---------- Arranque ---------- */
(async () => {
  try { YO = await api('api/yo'); }
  catch (e) { $('#vista').innerHTML = `<div class="aviso warn">${esc(e.message)}</div>`; return; }
  $('#yo').innerHTML = `${esc(YO.nombre)} <span class="sub">${esc(ROL[YO.rol] || YO.rol)}${YO.desarrollo ? ' · desarrollo' : ''}</span>`;
  if (YO.rol === 'sin_acceso') { $('#vista').innerHTML = '<div class="aviso warn">Su cuenta todavía no tiene acceso al Gestor CP. Pídale a un administrador de TRAZA que lo habilite.</div>'; return; }
  navegar();
})();
