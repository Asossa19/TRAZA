/* TRAZA Estación · portal del técnico (fase 3). Vistas: Inicio, Ronda, Tags, Preparar, Banco Presión, Trabajo (registrar la prueba),
   Mis pruebas, Prueba (revisar, enviar, etiqueta) y Equipos. El banco Temperatura (fase 5) está en temperatura.js. La página habla solo con esta PC (/api/…); el portal llama a TRAZA y a los agentes. */
'use strict';
const $ = s => document.querySelector(s);
const esc = v => String(v ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
let YO = null, INFO = null;

/* ---------- Utilidades ---------- */
async function api(ruta, opc = {}) {
  const o = { headers: {}, ...opc };
  if (o.json !== undefined) { o.body = JSON.stringify(o.json); o.headers['Content-Type'] = 'application/json'; o.method ??= 'POST'; delete o.json; }
  const r = await fetch(ruta, o);
  const txt = await r.text(); let d = null;
  try { d = txt ? JSON.parse(txt) : null; } catch { d = null; }
  if (!r.ok) { const e = new Error(d?.error || txt || `Error ${r.status}`); e.status = r.status; e.datos = d; throw e; }
  return d;
}
function toast(msg, err = false) {
  const t = $('#toast'); t.textContent = msg; t.className = err ? 'err' : ''; t.hidden = false;
  clearTimeout(toast.h); toast.h = setTimeout(() => t.hidden = true, err ? 8000 : 3500);
}
/* Indicador «TRAZA» de la cabecera (16-12-2026): la Estación no habla con el Historian, habla con TRAZA.
   Verde: TRAZA responde y HISTORIAN03 está conectado · ámbar: TRAZA responde pero HISTORIAN03 no (o en pausa) · gris: TRAZA no responde.
   Clic: estado de TRAZA y de HISTORIAN03, última lectura, tags nuevos y «Sincronizar ahora» (TRAZA lee HISTORIAN03 —máx. una vez
   por minuto—, detecta tags nuevos y actualiza temperatura y presión). Los tags nuevos sin ver se cuentan sobre el indicador. */
const HIST_TXT = { conectado: 'Conectado', desconectado: 'Sin conexión (¿VPN?)', pausa: 'En pausa', leyendo: 'Sincronizando…', comprobando: 'Comprobando…', desactivado: 'Desactivado' };
let LISTA = null, HIST = null, histOk = null, histT = null, histVisto = localStorage.getItem('estacion-hist-visto') || '', histAvisado = '';
let sincPedida = null;   // 30-12-2026: «Sincronizar ahora» en curso (ver revisarNovedades)
const hace = iso => { const m = Math.round((Date.now() - new Date(iso)) / 60000); return m < 1 ? 'hace un momento' : m < 60 ? `hace ${m} min` : m < 1440 ? `hace ${Math.round(m / 60)} h` : `hace ${Math.round(m / 1440)} d`; };
async function consultarTraza() {
  clearTimeout(histT);
  try { HIST = await api('/api/cp/historian/estado'); histOk = true; } catch { histOk = false; }
  try { LISTA = await api('/api/etiquetadora/lista'); } catch { }   // 28-12-2026: lista de tags de esta PC (Etiquetadora)
  pintarTraza();
  revisarNovedades();
  histT = setTimeout(consultarTraza, sincPedida ? 2000 : HIST?.conexion === 'leyendo' || LISTA?.actualizando ? 3000 : 60000);
}
function pintarTraza() {
  const p = $('#punto-traza'), n = $('#hist-n'), b = $('#hist-btn'); if (!p) return;
  const c = HIST?.conexion;
  p.className = 'punto ' + (!histOk ? '' : c === 'conectado' ? 'ok' : c === 'leyendo' ? 'ok pulso' : 'ocupado');
  const sinVer = histOk ? (HIST.nuevos || []).filter(x => x.asignado > histVisto) : [];
  n.textContent = sinVer.length; n.hidden = !sinVer.length;
  b.title = !histOk ? 'TRAZA no responde' : `TRAZA conectada · HISTORIAN03: ${HIST_TXT[c] || c}${sinVer.length ? ` · ${sinVer.length} tag(s) nuevo(s)` : ''}`;
  const clave = sinVer.map(x => x.tid).join(',');
  if (sinVer.length && clave !== histAvisado) { histAvisado = clave; toast(`${sinVer.length} tag${sinVer.length === 1 ? '' : 's'} nuevo${sinVer.length === 1 ? '' : 's'} en el Historian. Clic en «TRAZA» para verlos.`); }
  if (!$('#hist-panel').hidden) pintarPanelTraza();
}
function pintarPanelTraza() {
  const pn = $('#hist-panel');
  if (!histOk) { pn.innerHTML = `<div class="hist-cab"><span class="punto"></span><b>TRAZA</b><span class="chip">Sin conexión</span></div><p class="sub">La Estación no pudo comunicarse con TRAZA. Las pruebas se siguen guardando en esta PC y se envían cuando vuelva la conexión.</p>`; return; }
  const h = HIST, s = h.sincronizacion || {}, sinVer = new Set((h.nuevos || []).filter(x => x.asignado > histVisto).map(x => x.tid));
  pn.innerHTML = `<div class="hist-cab"><span class="punto ok"></span><b>TRAZA</b><span class="chip">Conectada</span></div>
    <dl class="hist-datos"><dt>HISTORIAN03 <span class="sub">(visto por TRAZA)</span></dt><dd><span class="punto ${h.conexion === 'conectado' || h.conexion === 'leyendo' ? 'ok' : 'ocupado'}"></span> ${esc(HIST_TXT[h.conexion] || h.conexion)}</dd>
      <dt>Última lectura</dt><dd>${h.ultima_lectura ? `${fFecha(h.ultima_lectura)} <span class="sub">${hace(h.ultima_lectura)}</span>` : '—'}</dd>
      ${s.fin ? `<dt>Última sincronización</dt><dd>${fFecha(s.fin)}${s.por ? ` <span class="sub">· ${esc(s.por)}</span>` : ''}</dd>` : ''}
      ${LISTA ? `<dt>Tags en esta PC</dt><dd>${LISTA.actualizando ? 'Actualizando…' : LISTA.total ? `${LISTA.total.toLocaleString('es-CR')} <span class="sub">${LISTA.actualizado ? 'actualizada ' + hace(LISTA.actualizado) : ''}</span>` : '—'}${LISTA.error ? ` <span class="sub" title="${esc(LISTA.error)}">(no se pudo actualizar)</span>` : ''}</dd>` : ''}</dl>
    ${s.en_curso || h.conexion === 'leyendo' ? `<div class="hist-msj">${esc(s.paso || 'Sincronizando…')}</div>` : s.fin && s.ok === false ? `<div class="hist-msj error">${esc(s.mensaje)}</div>` : ''}
    ${YO?.tecnico ? `<button class="primario" id="hist-sinc" type="button" ${h.conexion === 'leyendo' ? 'disabled' : ''}>Sincronizar ahora</button>
      <p class="sub">TRAZA lee HISTORIAN03, detecta tags nuevos y actualiza temperatura y presión; después esta PC actualiza su lista de tags.</p>` : ''}
    <div class="hist-nuevos"><h4>Tags nuevos <span class="sub">(últimos 14 días)</span></h4>
      ${(h.nuevos || []).length ? `<ul>${h.nuevos.slice(0, 40).map(x => `<li class="${sinVer.has(x.tid) ? 'sin-ver' : ''}"><b class="mono">${esc(x.nombre || x.tid)}</b>
        <span class="sub">${esc([x.tid, x.central, x.unidad].filter(Boolean).join(' · '))} · ${fDia(x.asignado)}</span></li>`).join('')}</ul>` : '<div class="sub">No hay tags nuevos en los últimos 14 días.</div>'}</div>`;
  $('#hist-sinc')?.addEventListener('click', async ev => {
    ev.currentTarget.disabled = true;
    sincPedida = { t: Date.now(), inicio: null };
    try { const r = await api('/api/cp/historian/buscar', { method: 'POST' }); sincPedida.inicio = r?.inicio || null; sincPedida.listo = true; toast('TRAZA está sincronizando con HISTORIAN03… Al terminar se muestra qué cambió.'); }
    catch (x) { sincPedida = { t: sincPedida.t, error: x.message, listo: true }; }
    consultarTraza();
  });
}
/* Novedades de la sincronización (30-12-2026): el mismo aviso que TRAZA (copia de cuerpoNovedades de Traza\web\app\novedades.js:
   si se cambia allá, cambiarlo aquí). Solo es un aviso visual: no lleva a ninguna página y no guarda nada en TRAZA; la última lectura
   mostrada se recuerda en este navegador para no repetirla. «Sincronizar ahora»: aparece siempre (con o sin cambios) y dice también
   qué tags llegaron a la lista de esta PC. Lecturas automáticas: aparece solo si hubo cambios. */
const NOV_TIPOS = { alta: ['Tags nuevos', 'ok'], baja: ['Tags eliminados', 'mal'], renombre: ['Renombrados', 'sim'], posible_renombre: ['Posibles renombres', 'sim'],
  configuracion: ['Cambios de configuración', 'pendiente'], adquisicion: ['Cambios de adquisición', 'pendiente'] };
const NOV_CAMPOS = { Description: 'Descripción', Unit: 'Unidad', MinEU: 'Mín. EU', MaxEU: 'Máx. EU', TopicKey: 'Topic', nombre: 'Nombre' };
let novVista = +(localStorage.getItem('estacion-nov-vista') || 0);
const ponerNovVista = h => { if (h > novVista) { novVista = h; localStorage.setItem('estacion-nov-vista', String(h)); } };
function cuerpoNovedades(d, extra = {}) {
  const e = esc, POR = 10;
  const nombreCopia = n => /presi/i.test(n) ? 'Presión' : /temperatura/i.test(n) ? 'Temperatura' : n;
  const cambio = c => `<div class="nov-cambio${NOV_CAMPOS[c.campo] ? '' : ' nov-otro'}"><span>${e(NOV_CAMPOS[c.campo] || c.campo)}</span>: <del>${e(c.antes == null || c.antes === '' ? '(vacío)' : c.antes)}</del> → <ins>${e(c.despues == null || c.despues === '' ? '(vacío)' : c.despues)}</ins></div>`;
  const tag = it => `<b class="mono">${e(it.nombre || it.tid || '')}</b>${it.central ? ` <span class="sub">· ${e(it.central)}</span>` : ''}`;
  const item = (tipo, it) => {
    if (tipo === 'posible_renombre')
      return `<li><span class="sub">Desaparecen:</span> ${(it.desaparecen || []).map(x => `<span class="mono">${e(x.nombre)}</span>`).join(', ') || '—'}
        <br><span class="sub">Aparecen:</span> ${(it.aparecen || []).map(x => `<span class="mono">${e(x.nombre)}</span>`).join(', ') || '—'}</li>`;
    if (tipo === 'renombre') return `<li><del class="mono">${e(it.antes || '')}</del> → ${tag(it)}</li>`;
    if (!it.tid && it.nota) return `<li><b>${e(it.grupo || '')}</b> <span class="sub">· ${e(it.nota)}</span>${(it.cambios || []).map(cambio).join('')}</li>`;
    return `<li>${tag(it)}${it.descripcion ? ` <span class="sub">· ${e(it.descripcion)}</span>` : ''}${it.nota ? ` <span class="sub">· ${e(it.nota)}</span>` : ''}${(it.cambios || []).map(cambio).join('')}</li>`;
  };
  const relevante = it => !it.tid || !(it.cambios || []).length || it.cambios.some(c => NOV_CAMPOS[c.campo]);   // los cambios de topic, IOServer o nodo, siempre
  const camposOtros = l => { const s = [...new Set(l.flatMap(it => (it.cambios || []).map(c => c.campo)))]; return s.slice(0, 4).join(', ') + (s.length > 4 ? '…' : ''); };
  const grupos = d?.grupos || [];
  const copias = (extra.copias || d?.copias || []).filter(c => c.nuevos || c.fuera || c.ok === false);
  const hay = d?.hay_cambios || copias.some(c => c.nuevos || c.fuera) || extra.local?.nuevos || extra.local?.fuera;
  const otros = grupos.some(g => g.items.some(it => (it.cambios || []).some(c => !NOV_CAMPOS[c.campo])));
  const lecturas = d?.corridas || [];
  const loc = extra.local;
  return `<div class="nov-cuerpo">
    ${extra.error ? `<div class="nov-msj error">${e(extra.error)}</div>` : ''}
    ${extra.mensaje ? `<div class="nov-msj">${e(extra.mensaje)}</div>` : ''}
    ${!extra.error ? `<div class="nov-resumen ${hay ? '' : 'sin'}">${hay ? '<b>Hubo cambios en HISTORIAN03.</b>' : '<b>Sin cambios:</b> no hay tags nuevos, eliminados, renombrados ni cambios de configuración.'}
      ${lecturas.length ? `<span class="sub">${lecturas.length === 1 ? `Lectura del ${fFecha(lecturas[0].fin || lecturas[0].inicio)}${lecturas[0].por ? ' · ' + e(lecturas[0].por) : ''}`
        : `${lecturas.length} lecturas, del ${fFecha(lecturas.at(-1).inicio)} al ${fFecha(lecturas[0].fin || lecturas[0].inicio)}`}</span>` : ''}</div>` : ''}
    ${grupos.length ? `<div class="nov-cuentas">${grupos.map(g => `<span class="chip ${(NOV_TIPOS[g.tipo] || [])[1] || ''}">${e((NOV_TIPOS[g.tipo] || [g.tipo])[0])} <b>${g.cantidad}</b></span>`).join('')}</div>` : ''}
    ${grupos.map(g => {
      // Primero los tags con cambios en los campos importantes; los que solo cambiaron otros campos, con «Ver todos los campos».
      const rel = g.items.filter(relevante), otr = g.items.filter(it => !relevante(it));
      const nRel = g.relevantes ?? rel.length, nOtr = g.cantidad - nRel;
      const mas = nRel - Math.min(rel.length, POR);
      return `<section class="nov-grupo"><h4>${e((NOV_TIPOS[g.tipo] || [g.tipo])[0])} <span class="sub">(${g.cantidad})</span></h4>
      <ul>${rel.slice(0, POR).map(it => item(g.tipo, it)).join('')}${otr.slice(0, POR).map(it => item(g.tipo, it).replace('<li>', '<li class="nov-otro">')).join('')}</ul>
      ${mas > 0 ? `<div class="sub">… y ${mas} más (el detalle completo está en TRAZA).</div>` : ''}
      ${nOtr > 0 ? `<div class="sub">${nRel ? 'Además, ' : ''}${nOtr} tag${nOtr === 1 ? '' : 's'} con cambios solo en otros campos (${e(camposOtros(otr))}).</div>` : ''}</section>`;
    }).join('')}
    ${otros ? `<label class="nov-todos"><input type="checkbox" data-nov-todos> Ver todos los campos que cambiaron</label>` : ''}
    ${copias.length ? `<section class="nov-grupo"><h4>Temperatura y Presión</h4><ul>${copias.map(c => `<li><b>${e(nombreCopia(c.nombre))}</b>:
      ${c.ok === false && !c.nuevos && !c.fuera ? 'no se pudo actualizar' : [c.nuevos ? `${c.nuevos} tag${c.nuevos === 1 ? '' : 's'} nuevo${c.nuevos === 1 ? '' : 's'} en su lista` : '',
        c.fuera ? `${c.fuera} tag${c.fuera === 1 ? '' : 's'} salió de su lista` : ''].filter(Boolean).join(' · ')}</li>`).join('')}</ul></section>` : ''}
    ${loc ? `<section class="nov-grupo"><h4>Lista de tags de esta PC</h4><ul><li>${loc.error ? e(loc.error)
      : !loc.nuevos && !loc.fuera ? `Actualizada: sin tags nuevos (${(LISTA?.total || 0).toLocaleString('es-CR')} tags).`
      : [loc.nuevos ? `${loc.nuevos} tag${loc.nuevos === 1 ? '' : 's'} agregado${loc.nuevos === 1 ? '' : 's'}${(loc.ejemplos || []).length ? `: <span class="mono">${loc.ejemplos.map(e).join(', ')}</span>${loc.nuevos > loc.ejemplos.length ? '…' : ''}` : ''}` : '',
         loc.fuera ? `${loc.fuera} tag${loc.fuera === 1 ? '' : 's'} quitado${loc.fuera === 1 ? '' : 's'} (dados de baja)` : ''].filter(Boolean).join('<br>')}</li></ul></section>` : ''}</div>`;
}
function abrirNovedades(d, extra = {}) {
  $('#hist-panel').hidden = true;
  dialogo(extra.titulo || 'Sincronización con HISTORIAN03', cuerpoNovedades(d, extra), {
    ok: null, ancho: 'min(720px, 94vw)',   // solo «Cerrar», la ✕ de arriba y Esc (30-12-2026)
    alAbrir: f => {
      f.insertAdjacentHTML('afterbegin', '<button value="cancelar" formnovalidate class="nov-x" aria-label="Cerrar" title="Cerrar (Esc)">✕</button>');
      f.querySelector('[data-nov-todos]')?.addEventListener('change', ev => f.querySelector('.nov-cuerpo').classList.toggle('nov-ver-todos', ev.target.checked));
    },
  });
  if (d?.hasta) ponerNovVista(d.hasta);   // se recuerda al mostrarlo (se cierre con «Cerrar», ✕ o Esc): no se repite
}
async function verNovedades(manual) {
  const s = HIST?.sincronizacion || {};
  if (manual) {
    if (manual.error) return abrirNovedades(null, { error: manual.error });
    const desde = s.corrida ? Math.min(novVista || s.corrida - 1, s.corrida - 1) : novVista;
    const d = await api(`/api/cp/historian/novedades?desde=${desde}`).catch(() => null);
    const c = LISTA?.cambio, local = LISTA?.error && !LISTA?.actualizando ? { error: LISTA.error } : c && new Date(c.fecha).getTime() >= manual.t - 1000 ? c : null;
    const sinLeer = s.corrida == null ? (s.mensaje || '').split(' Gestor')[0].split(' Verificaciones')[0] : '';
    return abrirNovedades(d, { mensaje: sinLeer, copias: s.corrida == null ? s.copias : null, error: s.ok === false && !(s.copias || []).some(c => c.ok === false) ? s.mensaje : null, local });   // si solo falló la copia, lo dice su sección
  }
  const d = await api(`/api/cp/historian/novedades?desde=${novVista}`).catch(() => null);
  if (d?.hay_cambios) abrirNovedades(d, { titulo: 'Cambios en HISTORIAN03' }); else if (d?.hasta) ponerNovVista(d.hasta);
}
function revisarNovedades() {
  if (!histOk || !HIST) return;
  const s = HIST.sincronizacion || {}, nov = HIST.novedades;
  if (sincPedida?.listo) {
    if (s.en_curso && !sincPedida.inicio) sincPedida.inicio = s.inicio;
    const tarde = Date.now() - sincPedida.t > 12 * 60000;
    const trazaLista = !s.en_curso && s.fin && (!sincPedida.inicio || s.inicio === sincPedida.inicio);
    // Después de TRAZA, esta PC actualiza su lista de tags: se espera también a eso.
    const listaLista = LISTA && !LISTA.actualizando && LISTA.ultimo_intento && new Date(LISTA.ultimo_intento).getTime() >= sincPedida.t - 1000;
    if (sincPedida.error || (trazaLista && listaLista) || tarde) { const p = sincPedida; sincPedida = null; verNovedades(p); }
    return;
  }
  if (sincPedida || !nov) return;
  if (!novVista) { ponerNovVista(nov.ultima_lectura || 0); return; }   // la primera vez en este navegador no se muestra lo anterior
  if (nov.ultima_con_cambios > novVista && !document.querySelector('dialog[open]') && !revisarNovedades.pidiendo) {
    revisarNovedades.pidiendo = true;
    verNovedades().finally(() => { revisarNovedades.pidiendo = false; ponerNovVista(nov.ultima_con_cambios); });
  }
}
document.addEventListener('click', ev => {
  if (ev.target.closest?.('#hist-btn')) {
    const pn = $('#hist-panel'); pn.hidden = !pn.hidden;
    if (!pn.hidden) {
      pintarPanelTraza();
      const ult = (HIST?.nuevos || []).map(x => x.asignado).sort().pop();
      if (histOk && ult && ult > histVisto) { histVisto = ult; localStorage.setItem('estacion-hist-visto', ult); $('#hist-n').hidden = true; }
    }
  } else if (!ev.target.closest?.('.hist-menu')) { const pn = $('#hist-panel'); if (pn) pn.hidden = true; }
});
addEventListener('keydown', ev => { if (ev.key === 'Escape' && !$('#hist-panel').hidden) { $('#hist-panel').hidden = true; ev.stopImmediatePropagation(); } }, true);
const fFecha = iso => iso ? new Date(iso).toLocaleString('es-CR', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: false }) : '—';
const fDia = iso => { if (!iso) return '—'; const d = iso.length === 10 ? new Date(iso + 'T12:00:00') : new Date(iso); return d.toLocaleDateString('es-CR', { day: '2-digit', month: '2-digit', year: 'numeric' }); };
const fNum = (v, d = 3) => v == null || !isFinite(v) ? '—' : Number(v).toFixed(d);
const fSig = (v, d = 3) => v == null || !isFinite(v) ? '—' : (v > 0 ? '+' : '') + Number(v).toFixed(d);
const num = v => { if (v === '' || v == null) return null; const n = Number(String(v).replace(',', '.')); return isFinite(n) ? n : NaN; };
const chip = (clase, txt) => `<span class="chip ${esc(clase)}">${esc(txt)}</span>`;
const rangoTxt = (a, b) => a == null || b == null ? '—' : `${+a} a ${+b} bar`;
const rondaTxt = r => r.nombre.toUpperCase().startsWith(String(r.central).toUpperCase()) ? r.nombre : `${r.central} · ${r.nombre}`;
const FASE = { verificacion: 'Verificación', as_found: 'As-found (como se encontró)', as_left: 'As-left (como se dejó)' };
const RES = { cumple: ['cumple', 'Cumple'], no_cumple: ['no_cumple', 'No cumple'], sin_veredicto: ['info', 'Sin veredicto'] };
const chipRes = r => r ? chip(...(RES[r] || ['info', r])) : '';
const EST_REG = { sin_asociar: 'Sin asociar (prueba libre)', sin_enviar: 'Sin enviar', pendiente: 'Pendiente', enviando: 'Enviando…', recibida: 'Enviada', rechazada: 'Rechazada', descartada: 'Descartada' };
const chipReg = e => chip(e.estado, EST_REG[e.estado] || e.estado);
const EST_RONDA = { programada: ['info', 'Programada'], en_curso: ['aviso', 'En curso'], atrasada: ['mal', 'Atrasada'], cerrada: ['ok', 'Cerrada'] };
const chipRonda = r => chip(...(EST_RONDA[r.estado] || ['info', r.estado]));
const EST_TAG_RONDA = { pendiente: ['info', 'Pendiente'], por_aprobar: ['por_aprobar', 'Enviada, por aprobar'], aprobada: ['aprobada', 'Aprobada'], rechazada: ['rechazada', 'Rechazada'] };
const EST_TRAB = { preparado: ['info', 'Preparado'], cargado: ['cargado', 'En el 754'], cerrado: ['ok', 'Terminado'], anulado: ['anulado', 'Anulado'] };
const chipTrab = t => chip(...(EST_TRAB[t.estado] || ['info', t.estado])) + (t.simulada ? ' ' + chip('sim', 'Práctica') : '');
/* Qué le falta a un trabajo de presión abierto (28-12-2026). prueba: id de la prueba registrada que falta enviar (o que TRAZA no aceptó). */
function siguienteTrab(t, reg) {
  const mias = reg.filter(e => e.trabajoId === t.id && e.estado !== 'descartada');
  const porEnviar = mias.filter(e => ['sin_enviar', 'pendiente', 'enviando', 'rechazada'].includes(e.estado)).sort((a, b) => new Date(b.inicio) - new Date(a.inicio))[0];
  if (porEnviar) return { prueba: porEnviar.id, texto: 'Revisar y enviar' };
  const fases = t.config?.fases || ['verificacion'];
  if (fases.includes('as_left') && mias.some(e => e.fase === 'as_found' && e.estado === 'recibida') && !mias.some(e => e.fase === 'as_left')) return { texto: 'Registrar As-left' };
  return { texto: t.estado === 'preparado' ? 'Abrir' : 'Registrar resultado' };
}
const TIPO = { transmisor: 'Transmisor 4-20 mA', presostato: 'Presostato' };
// Patrones de Gestor CP: se muestran por su descripción (p. ej. «Patrón Alta Presión»), luego equipo, serie y rango.
const TIPO_PATRON = { calibrador: 'Calibrador', modulo_presion: 'Módulo de presión', bomba: 'Bomba', manometro: 'Manómetro', otro: 'Otro' };
const rangoPatron = x => x.rango_min != null && x.rango_max != null ? `${+x.rango_min} a ${+x.rango_max} ${esc(x.unidad || 'bar')}` : '—';
const patronTxt = x => `<b>${esc(x.descripcion || TIPO_PATRON[x.tipo] || x.tipo)}</b> · ${esc([x.marca, x.modelo].filter(Boolean).join(' '))} · S/N ${esc(x.serie)} · ${rangoPatron(x)}`;
const esMia = r => !r.tecnicos?.length || r.tecnicos.some(c => c.toLowerCase() === (YO?.cuenta || '').toLowerCase());
// R3: el calendario (rondas) es uno solo para los dos bancos; las páginas de ronda y de tags tienen una pestaña por banco.
const pestBanco = (actual, presion, temperatura) => `<div class="fila pest-banco">${[['presion', 'Presión', presion], ['temperatura', 'Temperatura', temperatura]]
  .map(([k, n, h]) => `<a class="boton chico ${k === actual ? 'primario' : ''}" href="${h}">${icono(k)} ${n}</a>`).join('')}</div>`;
const barraBanco = (n, probados, total, aprobados, href) => `<a class="barra-banco" href="${href}" onclick="event.stopPropagation()"><span>${n}</span>
  <div class="barra-av"><span style="width:${total ? Math.round(100 * probados / total) : 0}%"></span></div><small>${probados} de ${total} · ${aprobados} aprobados</small></a>`;
// 09-12-2026: cada ronda se abre dentro de «Mis pruebas» (#/pruebas/ronda/<id>/<banco>), con una pestaña por banco y sus pruebas.
// Sin banco indicado se abre el último que usó el técnico.
const rutaRonda = (id, banco) => `#/pruebas/ronda/${id}/${banco || localStorage.getItem('traza-banco') || 'presion'}`;
const pestRonda = (actual, id) => pestBanco(actual, rutaRonda(id, 'presion'), rutaRonda(id, 'temperatura'));
const enCurso = r => r.estado === 'en_curso' || r.estado === 'atrasada';
// Las pruebas migradas de la Estación anterior no traen rondaId: se reconocen por el nombre y la central de la ronda.
const deRonda = (e, r) => !e.fueraRonda && !e.simulada && !e.libre && (e.rondaId != null ? e.rondaId === r.id : !!e.ronda && e.ronda === r.nombre && (!e.central || e.central === r.central));
const diasRestan = r => Math.ceil((new Date(r.fin + 'T23:59:59') - new Date()) / 864e5);
// KPIs de una ronda (los dos bancos sumados) y una barra por banco; cp y ct son la misma ronda vista por Gestor CP y Gestor CT.
function kpisRonda(id, cp, ct, r) {
  const n = k => (cp?.[k] || 0) + (ct?.[k] || 0), total = n('tags_total'), prob = n('tags_probados');
  const d = enCurso(r) ? diasRestan(r) : null;
  return `<div class="kpis-ronda">${[['Tags', total], ['Probados', prob], ['Aprobados', n('tags_aprobados')], ['Por aprobar', n('n_por_aprobar')], ['Faltan', Math.max(0, total - prob)],
      ...(d != null ? [[d < 0 ? 'Días de atraso' : 'Días restantes', Math.abs(d)]] : [])].map(([t, x]) => `<div><b>${x}</b><span>${t}</span></div>`).join('')}</div>
    ${cp?.tags_total ? barraBanco('Presión', cp.tags_probados, cp.tags_total, cp.tags_aprobados, rutaRonda(id, 'presion')) : ''}
    ${ct?.tags_total ? barraBanco('Temperatura', ct.tags_probados, ct.tags_total, ct.tags_aprobados, rutaRonda(id, 'temperatura')) : ''}`;
}
// «Seleccionar tag…» (bancos): lleva a la ronda en curso del técnico, en la pestaña de ese banco. Con varias rondas, a «Mis pruebas» para elegir.
async function irRondaEnCurso(banco) {
  localStorage.setItem('traza-banco', banco);
  const rs = (await api(`/api/${banco === 'presion' ? 'cp' : 'ct'}/rondas`).catch(() => [])).filter(r => enCurso(r) && esMia(r));
  if (rs.length === 1) return irA(rutaRonda(rs[0].id, banco));
  if (!rs.length) toast('No tiene rondas en curso. Para un tag fuera de ronda use «Tags».');
  irA('#/pruebas');
}
// R3b: revisión del ingeniero en TRAZA de las pruebas enviadas desde esta PC (Gestor CP o Gestor CT según el banco), como «Mis pruebas» de la
// Estación anterior. Devuelve { id: prueba del servidor }. Si TRAZA no responde, ese banco queda sin dato (no es un error de la PC).
const REV_ING = { recibida: ['por_aprobar', 'Por aprobar'], aprobada: ['aprobada', 'Aprobada'], rechazada: ['rechazada', 'Rechazada'], simulada: ['sim', 'Simulada'] };
const chipRevIng = sv => chip(...(REV_ING[sv.estado] || ['info', sv.estado]));
async function revisionServidor(reg) {
  const m = {}, env = reg.filter(e => e.estado === 'recibida');
  const pedir = async (banco, gestor) => {
    const ids = env.filter(e => e.banco === banco).map(e => e.id);
    for (let i = 0; i < ids.length; i += 100)
      for (const p of await api(`/api/${gestor}/pruebas?limite=300&ids=${ids.slice(i, i + 100).join(',')}`)) m[p.id] = p;
  };
  await Promise.all([pedir('presion', 'cp').catch(() => { }), pedir('temperatura', 'ct').catch(() => { })]);
  return m;
}
// Rechazada por el ingeniero y sin una prueba posterior (del mismo tag y banco) que la reemplace: hay que repetirla.
const clavePrueba = e => `${e.banco}|${e.tid || 'libre:' + e.sensor}`;
const porRepetir = (reg, rv) => reg.filter(e => rv[e.id]?.estado === 'rechazada'
  && !reg.some(o => clavePrueba(o) === clavePrueba(e) && o.inicio > e.inicio && o.estado !== 'descartada' && rv[o.id]?.estado !== 'rechazada'));
// Una prueba de temperatura enviada se puede corregir (tag, datos del sensor, ficha, observaciones) si no está rechazada ni tiene otra corrección esperando.
// 28-12-2026: también presión (tag, marca/modelo/serie, ficha, observaciones y fotos nuevas; si ya está aprobada, la revisa el ingeniero).
const rutaCorregir = e => (e.banco === 'presion' ? '#/presion/corregir/' : '#/temperatura/corregir/') + e.id;
const puedeCorregir = (e, sv) => (e.banco === 'temperatura' || e.banco === 'presion') && e.estado === 'recibida' && sv && sv.estado !== 'rechazada' && !(sv.correccion_pendiente > 0) && YO?.tecnico !== false;
function celdaRevision(e, sv, repetir) {
  if (e.estado !== 'recibida') return '<span class="sub">—</span>';
  if (!sv) return '<span class="sub">sin dato de TRAZA</span>';
  const cambioTag = sv.rev > 0 && (sv.tid || null) !== (e.tid || null);
  return `${chipRevIng(sv)}${sv.rev > 0 ? ' ' + chip('info', 'Rev. ' + sv.rev) : ''}${sv.correccion_pendiente > 0 ? ' ' + chip('aviso', 'Corrección por aprobar') : ''}
    ${repetir ? '<div class="mal-txt"><b>Repetir la prueba</b></div>' : ''}${cambioTag ? `<div class="sub">corregida: ahora ${esc(sv.tag_nombre || 'sin tag')}</div>` : ''}
    ${sv.observaciones ? `<div class="sub">${esc(sv.observaciones)}${sv.revisor_nombre ? ' — ' + esc(sv.revisor_nombre) : ''}</div>` : ''}`;
}

/* ---------- Diálogo genérico ---------- */
function dialogo(titulo, cuerpo, { ok = 'Aceptar', alAceptar, ancho, alAbrir } = {}) {
  const dlg = $('#dlg'), f = $('#dlgForm');
  dlg.style.width = ancho || '';
  f.innerHTML = `<h2>${esc(titulo)}</h2>${cuerpo}<div class="msg-error" id="dlgErr"></div>
    <div class="acciones"><button value="cancelar" formnovalidate>Cerrar</button>${ok ? `<button class="primario" value="ok">${esc(ok)}</button>` : ''}</div>`;
  f.onsubmit = async ev => {
    if (ev.submitter?.value !== 'ok') return;
    ev.preventDefault();
    const b = ev.submitter; b.disabled = true; $('#dlgErr').textContent = '';
    try { if (alAceptar) await alAceptar(new FormData(f), f); dlg.close(); }
    catch (e) { $('#dlgErr').textContent = e.message; }
    finally { b.disabled = false; }
  };
  dlg.showModal(); alAbrir?.(f);
}

/* ---------- Íconos (mismos trazos que el portal TRAZA, 24×24) ---------- */
const IC = {
  inicio: '<path d="M4 11l8-7 8 7"/><path d="M6 9.5V20h12V9.5"/><path d="M10 20v-5h4v5"/>',
  temperatura: '<path d="M14 14.8V5a2 2 0 0 0-4 0v9.8a4 4 0 1 0 4 0z"/><path d="M12 11v6"/><path d="M17 6h3M17 10h3"/>',
  presion: '<circle cx="12" cy="13" r="8"/><path d="M12 13l4-4"/><circle cx="12" cy="13" r="1.2"/><path d="M8 3h8"/><path d="M12 3v2"/>',
  pruebas: '<rect x="5" y="3.5" width="14" height="17" rx="2"/><path d="M9 3.5h6v3H9z"/><path d="M8.5 12.5l2 2 4-4"/><path d="M8.5 17h7"/>',
  tags: '<path d="M4 6h10M4 12h7M4 18h6"/><circle cx="16.5" cy="15.5" r="3.5"/><path d="M19 18l2.5 2.5"/>',
  sensores: '<path d="M9 3h6v4H9z"/><path d="M12 7v9"/><circle cx="12" cy="18.5" r="2.5"/><path d="M5 11h3M16 11h3"/>',
  etiquetadora: '<path d="M3.5 12.5V5a1.5 1.5 0 0 1 1.5-1.5h7.5l8 8a1.5 1.5 0 0 1 0 2.1l-6.4 6.4a1.5 1.5 0 0 1-2.1 0z"/><circle cx="8" cy="8" r="1.4"/>',
  equipos: '<rect x="6" y="6" width="12" height="12" rx="1.5"/><path d="M9 2v4M15 2v4M9 18v4M15 18v4M2 9h4M2 15h4M18 9h4M18 15h4"/>',
  sol: '<circle cx="12" cy="12" r="4"/><path d="M12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4"/>',
  luna: '<path d="M20 14.5A8 8 0 1 1 9.5 4a6.5 6.5 0 0 0 10.5 10.5z"/>',
  abajo: '<path d="M6 9l6 6 6-6"/>',
  externo: '<path d="M14 4h6v6M20 4l-9 9M18 14v5a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V7a1 1 0 0 1 1-1h5"/>',
  pc: '<rect x="3" y="4" width="18" height="12" rx="1.5"/><path d="M9 20h6M12 16v4"/>',
};
const icono = n => `<svg class="ic" viewBox="0 0 24 24" aria-hidden="true">${IC[n] || ''}</svg>`;

/* ---------- Barra superior: menú, tema y menú de usuario (como el portal TRAZA) ---------- */
const MENU = [
  ['#/', 'inicio', 'Inicio', ''],
  ['#/pruebas', 'pruebas', 'Mis pruebas', '<span class="cuenta alerta" id="nSinEnviar" hidden></span>'],
  ['#/banco', 'presion', 'Banco Presión', '<span class="cuenta" id="nTrabajos" hidden></span>'],
  ['#/temperatura', 'temperatura', 'Banco Temperatura', ''],
  ['#/tags', 'tags', 'Tags', ''],
  ['#/etiquetadora', 'etiquetadora', 'Etiquetadora', ''],
  ['#/equipos', 'equipos', 'Equipos', ''],
];
$('#menu').innerHTML = MENU.map(([h, ic, t, extra]) => `<a href="${h}" title="${esc(t)}">${icono(ic)}<span class="txt">${esc(t)}</span>${extra}</a>`).join('');
$('#ic-abajo').innerHTML = icono('abajo');
const tema = () => document.documentElement.dataset.tema;
const pintarBotonTema = () => { $('#tema').innerHTML = icono(tema() === 'oscuro' ? 'sol' : 'luna'); };
function cambiarTema() {
  document.documentElement.dataset.tema = tema() === 'oscuro' ? 'claro' : 'oscuro';
  localStorage.setItem('traza-tema', tema()); pintarBotonTema(); pintarMenuUsuario();
}
$('#tema').addEventListener('click', cambiarTema);
pintarBotonTema();
const ROL = { owner: 'Owner', admin: 'Administrador', tecnico: 'Técnico', sin_acceso: 'Sin acceso' };
const iniciales = n => { const p = String(n || '?').trim().split(/\s+/); return ((p[0]?.[0] || '') + (p.length > 1 ? p[p.length - 1][0] : '')).toUpperCase(); };
function pintarMenuUsuario() {
  const y = YO, i = INFO;
  $('#menu-usuario').innerHTML = `
    ${y ? `<div class="mu-cab"><span class="avatar grande">${esc(iniciales(y.nombre))}</span><div><b>${esc(y.nombre)}</b><small>${esc(y.cuenta)}</small></div></div>
    <div class="mu-perfil"><span class="chip ${y.tecnico ? 'ok' : ''}">${esc(ROL[y.rol] || y.rol)}</span>${y.tecnico ? '<small>Puede preparar y enviar pruebas</small>' : '<small>Solo consulta</small>'}</div>
    <div class="mu-perfil tenue"><small>Entra con su cuenta de Windows: no hay contraseñas propias.</small></div>`
    : '<div class="mu-perfil tenue"><small>Sin conexión con TRAZA.</small></div>'}
    ${i ? `<a href="${esc(i.traza)}" target="_blank" rel="noopener" role="menuitem">${icono('externo')} Abrir TRAZA${i.desarrollo ? ' (desarrollo)' : ''}</a>` : ''}
    <button type="button" role="menuitem" id="mu-tema">${icono(tema() === 'oscuro' ? 'sol' : 'luna')} Tema ${tema() === 'oscuro' ? 'claro' : 'oscuro'}</button>
    <div class="mu-pie">${i ? `${icono('pc')} ${esc(i.equipo)} · TRAZA Estación ${esc(i.version)}` : 'TRAZA Estación'} · Automatización · Generación</div>`;
  $('#mu-tema').onclick = cambiarTema;
  $('#menu-usuario').querySelectorAll('a').forEach(a => a.addEventListener('click', cerrarMenuUsuario));
}
function cerrarMenuUsuario() { $('#menu-usuario').classList.add('oculto'); $('#usuario-btn').setAttribute('aria-expanded', 'false'); }
$('#usuario-btn').addEventListener('click', e => {
  e.stopPropagation();
  const abierto = $('#menu-usuario').classList.toggle('oculto') === false;
  $('#usuario-btn').setAttribute('aria-expanded', String(abierto));
});
document.addEventListener('click', e => { if (!e.target.closest('.usuario-menu')) cerrarMenuUsuario(); });
document.addEventListener('keydown', e => { if (e.key === 'Escape') cerrarMenuUsuario(); });

/* ---------- Encabezado: contadores y estado del agente ---------- */
async function refrescarEncabezado() {
  try {
    const [reg, trab, ag, coms] = await Promise.all([api('/api/registro'), api('/api/presion/trabajos'), api('/api/754/estado'), api('/api/puertos').catch(() => null)]);
    const n = reg.filter(e => e.estado === 'sin_enviar' || e.estado === 'pendiente' || e.estado === 'rechazada').length;
    $('#nSinEnviar').hidden = !n; $('#nSinEnviar').textContent = n;
    $('#nTrabajos').hidden = !trab.length; $('#nTrabajos').textContent = trab.length;
    const p = $('#punto754');
    // 09-12-2026: verde solo con el cable del 754 conectado (su COM existe); con el agente en marcha y sin cable, gris.
    const com = ag.estado?.puerto, cable = !coms || !com || coms.includes(com);
    p.className = 'punto ' + (!ag.conectado ? 'mal' : ag.estado?.ocupado ? 'ocupado' : cable ? 'ok' : '');
    $('#estado754').title = !ag.conectado ? 'Agente del 754: sin conexión' : ag.estado?.ocupado ? `Agente del 754: ocupado (${ag.estado.operacion})`
      : cable ? `754: cable conectado (${com}). Se confirma con «Identificar el 754».` : `754 desconectado: el agente está en marcha, pero no hay cable en ${com}.`;
  } catch { }
  refrescarImpresora();
}

// 28-12-2026: la impresora de etiquetas en el encabezado, junto al 754 y el pozo. Verde: Windows la ve conectada;
// gris: instalada pero apagada o sin cable; rojo: no está instalada en esta PC. (Si falta el cartucho, se confirma en la prueba física.)
async function refrescarImpresora() {
  const p = $('#puntoEtq'), a = $('#estadoEtq'); if (!p) return;
  try {
    const e = await api('/api/etiqueta/estado');
    a.querySelector('span:last-child').textContent = e.impresora || 'Etiquetas';
    p.className = 'punto ' + (!e.lista ? 'mal' : e.conectada === false ? '' : 'ok');
    a.title = !e.lista ? `Impresora de etiquetas: ${e.mensaje || 'no disponible'}`
      : e.conectada === false ? e.mensaje || `${e.impresora}: sin conexión`
      : `${e.impresora} conectada${e.anchoMm ? ` · cartucho de ${e.anchoMm} × ${e.altoMm} mm` : ''}. Clic para abrir la Etiquetadora.`;
  } catch { p.className = 'punto mal'; a.title = 'Impresora de etiquetas: no se pudo consultar.'; }
}

/* ---------- Router ---------- */
const RUTAS = [
  [/^#?\/?$/, vInicio], [/^#\/tags$/, vTags], [/^#\/preparar\/([^?]+)$/, vPreparar],
  [/^#\/banco$/, vBanco], [/^#\/trabajo\/([^?]+)$/, vTrabajo], [/^#\/pruebas$/, vPruebas], [/^#\/pruebas\/lista$/, vPruebasLista], [/^#\/pruebas\/ronda\/(\d+)\/presion$/, vRonda],
  [/^#\/ronda\/(\d+)$/, (v, id) => location.replace(rutaRonda(id, 'presion'))], [/^#\/prueba\/([^?]+)$/, vPrueba], [/^#\/equipos$/, vEquipos], [/^#\/etiquetadora$/, vEtiquetadora],
];
const params = () => new URLSearchParams(location.hash.split('?')[1] || '');

/* ---------- Volver (28-12-2026): mismo patrón en todas las páginas internas ----------
   volver(href, texto): botón «← texto» dentro de la cabecera; el CSS lo pone arriba a la izquierda, encima del título. La tecla Esc lo pulsa
   (si no hay un diálogo abierto; dentro de un campo, el primer Esc solo sale del campo). Las páginas del menú no lo llevan.
   volverAnterior(href, texto): vuelve a la página de la Estación de donde vino (si es una de las conocidas); si no, a href. */
let PAG_ACTUAL = null, PAG_PREVIA = null;
function volver(href, texto) { return `<a class="boton volver" href="${href}" data-volver title="Volver a ${esc(texto)} (tecla Esc)">← ${esc(texto)}</a>`; }
function nombrePagina(h) {
  const r = (h || '').split('?')[0];
  return r === '#/' || r === '' ? 'Inicio' : r === '#/pruebas' || r === '#/pruebas/lista' ? 'Mis pruebas' : /^#\/pruebas\/ronda\//.test(r) ? 'La ronda'
    : r === '#/tags' || r === '#/tags/temperatura' ? 'Tags' : /^#\/tags\/temperatura\/./.test(r) ? 'Ficha del tag' : r === '#/banco' ? 'Banco Presión'
    : r === '#/temperatura' ? 'Banco Temperatura' : /^#\/trabajo\//.test(r) ? 'Trabajo' : null;
}
function volverAnterior(href, texto) { const n = PAG_PREVIA && nombrePagina(PAG_PREVIA); return n ? volver(PAG_PREVIA, n) : volver(href, texto); }
addEventListener('keydown', ev => {
  if (ev.key !== 'Escape' || ev.defaultPrevented || document.querySelector('dialog[open]')) return;
  if (!$('#menu-usuario')?.classList.contains('oculto')) return;   // ese Esc cierra el menú del usuario
  const t = ev.target;
  if (t?.closest?.('input, textarea, select, [contenteditable="true"]')) { t.blur(); return; }
  const b = $('#vista [data-volver]');
  if (b) { ev.preventDefault(); b.click(); }
});

async function navegar() {
  if ((location.hash || '#/') !== PAG_ACTUAL) { PAG_PREVIA = PAG_ACTUAL; PAG_ACTUAL = location.hash || '#/'; }
  const h = location.hash.split('?')[0] || '#/';
  document.querySelectorAll('#menu a').forEach(a => a.classList.toggle('activo', h === a.getAttribute('href') || (a.getAttribute('href') !== '#/' && h.startsWith(a.getAttribute('href')))));
  const v = $('#vista');
  for (const [re, f] of RUTAS) {
    const m = h.match(re);
    if (m) {
      v.innerHTML = '<div class="vacio">Cargando…</div>';
      try { await f(v, ...m.slice(1).map(decodeURIComponent)); }
      catch (e) { v.innerHTML = `<div class="panel"><div class="aviso mal">${esc(e.message)}</div></div>`; }
      refrescarEncabezado();
      return;
    }
  }
  v.innerHTML = '<div class="vacio">Página no encontrada.</div>';
}
const irA = h => { if (location.hash === h) navegar(); else location.hash = h; };
addEventListener('hashchange', navegar);

/* ================= Inicio ================= */
async function vInicio(v) {
  const [rondas, trab, reg, rct, pozoEst] = await Promise.all([api('/api/cp/rondas'), api('/api/presion/trabajos'), api('/api/registro'),
    api('/api/ct/rondas').catch(() => []), api('/api/pozo/estado').catch(() => null)]);
  const ctPorId = new Map(rct.map(r => [r.id, r]));   // las rondas son las mismas en los dos bancos (mismo id)
  const abiertas = rondas.filter(r => r.estado === 'en_curso' || r.estado === 'atrasada');
  const mias = abiertas.filter(esMia), otras = abiertas.filter(r => !esMia(r));
  const prox = rondas.filter(r => r.estado === 'programada' && esMia(r)).sort((a, b) => a.inicio.localeCompare(b.inicio)).slice(0, 3);
  const sinEnviar = reg.filter(e => e.estado === 'sin_enviar'), pend = reg.filter(e => e.estado === 'pendiente'), rech = reg.filter(e => e.estado === 'rechazada');
  // Clic en la ronda: «Mis pruebas» con esa ronda abierta (en el último banco usado); clic en una barra: ese banco.
  const tarjeta = r => `<div class="tarjeta" onclick="irA(rutaRonda(${r.id}))">
      <div class="t-cab"><h3>${esc(rondaTxt(r))}</h3>${chipRonda(r)}</div>
      <div class="sub">${fDia(r.inicio)} al ${fDia(r.fin)}${r.tipo === 'puntual' ? ' · puntual' : ''}</div>
      <div class="t-pie">${kpisRonda(r.id, r, ctPorId.get(r.id), r)}</div></div>`;
  const pb = pozoEst?.barrido, pt = pozoEst?.trabajo;
  v.innerHTML = `
    ${sinEnviar.length || pend.length || rech.length ? `<div class="aviso">${[
      sinEnviar.length ? `${sinEnviar.length} prueba(s) sin enviar` : '', pend.length ? `${pend.length} pendiente(s) de llegar a TRAZA` : '', rech.length ? `${rech.length} rechazada(s) por TRAZA` : '']
      .filter(Boolean).join(' · ')}. <a href="#/pruebas">Ir a Mis pruebas</a></div>` : ''}
    <div id="avisoRevIng"></div>
    ${trab.length ? `<div class="aviso info">${trab.length} trabajo(s) abierto(s) en el banco Presión. <a href="#/banco">Ir al banco</a></div>` : ''}
    ${pb?.activo ? `<div class="aviso info">Prueba de temperatura en curso: <b>${esc(pb.trabajo?.tag || 'prueba libre')}</b>, punto ${pb.actual + 1} de ${pb.puntos.length}. <a href="#/temperatura">Ver la prueba</a></div>`
      : pt?.ficha ? `<div class="aviso info">Banco Temperatura: tiene preparado <b>${esc(pt.libre ? 'una prueba libre' : pt.tag)}</b>. <a href="#/temperatura">Ir a la prueba</a></div>` : ''}
    <div class="panel"><div class="cabecera"><h2>Mis rondas en curso</h2><div class="fila"><a class="boton" href="#/tags">Otro tag de presión…</a><a class="boton" href="#/tags/temperatura">Otro tag de temperatura…</a><button onclick="pruebaLibre()" title="Verificar en el pozo un sensor que no está instalado en un tag (repuesto o sensor nuevo)">Prueba libre (sensor sin tag)…</button></div></div>
      <div class="sub" style="margin-bottom:8px">Clic en la ronda para abrirla en «Mis pruebas»; clic en «Presión» o «Temperatura» para ir directo a ese banco.</div>
      ${mias.length ? `<div class="rejilla ancha">${mias.map(tarjeta).join('')}</div>` : '<div class="vacio">No tiene rondas en curso asignadas. Para probar un tag use «Otro tag (fuera de ronda)».</div>'}
    </div>
    ${prox.length ? `<div class="panel"><h2>Próximas</h2><div class="rejilla">${prox.map(tarjeta).join('')}</div></div>` : ''}
    ${otras.length ? `<div class="panel"><h2>Otras rondas en curso</h2><div class="sub" style="margin-bottom:8px">Asignadas a otros técnicos.</div><div class="rejilla">${otras.map(tarjeta).join('')}</div></div>` : ''}`;
  // Rechazadas por el ingeniero (R3b): se consulta a TRAZA después de pintar, para no demorar el Inicio.
  const box = $('#avisoRevIng');
  if (reg.some(e => e.estado === 'recibida')) {
    const rep = porRepetir(reg, await revisionServidor(reg));
    if (rep.length && box.isConnected) box.innerHTML = `<div class="aviso mal"><b>${rep.length} prueba(s) rechazada(s) por el ingeniero: hay que repetirlas.</b>
      ${rep.slice(0, 5).map(e => esc(e.tag || 'prueba libre')).join(', ')}${rep.length > 5 ? '…' : ''}. <a href="#/pruebas/lista?estado=rechazada_ing">Ver en Mis pruebas</a></div>`;
  }
}

/* ================= Ronda ================= */
async function vRonda(v, id) {
  const [d, trab, reg] = await Promise.all([api(`/api/cp/rondas/${id}`), api('/api/presion/trabajos'), api('/api/registro')]);
  localStorage.setItem('traza-banco', 'presion');
  const r = d.ronda, abiertos = new Map(trab.map(t => [t.tid, t]));
  const ug = [...new Set(d.tags.map(t => t.unidad_gen || 'Comunes'))].sort();
  let filtro = '', unidad = '';
  const pintar = () => {
    const q = filtro.toLowerCase().split(/\s+/).filter(Boolean);
    const tags = d.tags.filter(t => (!unidad || (t.unidad_gen || 'Comunes') === unidad) && q.every(w => `${t.tid} ${t.tag} ${t.descripcion || ''} ${t.sensor_serie || ''}`.toLowerCase().includes(w)));
    $('#tagsRonda').innerHTML = tags.length ? tags.map(t => {
      const tr = abiertos.get(t.tid), er = EST_TAG_RONDA[t.estado_ronda] || ['info', t.estado_ronda];
      return `<tr><td><b>${esc(t.tag)}</b><div class="sub">${esc(t.tid)} · ${esc(t.descripcion || '')}</div></td>
        <td>${esc(t.clase === 'transmisor' ? 'Transmisor' : 'Presostato')}</td>
        <td>${t.con_sensor ? esc([t.sensor_marca, t.sensor_modelo].filter(Boolean).join(' ') || (t.sensor_serie ? 'S/N ' + t.sensor_serie : 'Sin marca ni modelo')) + (t.rango_min != null ? `<div class="sub">${rangoTxt(t.rango_min, t.rango_max)}</div>` : '') : '<span class="sub">Sin sensor</span>'}</td>
        <td>${chip(...er)}${t.resultado_ronda ? ' ' + chipRes(t.resultado_ronda) : ''}</td>
        <td style="text-align:right">${tr ? `<a class="boton" href="#/trabajo/${tr.id}">Trabajo abierto</a>` : r.estado === 'cerrada' ? '' : `<button class="${t.estado_ronda === 'pendiente' ? 'primario' : ''}" onclick="irA('#/preparar/${t.tid}?ronda=${r.id}')">Preparar</button>`}</td></tr>`;
    }).join('') : '<tr><td colspan="5" class="vacio">Ningún tag coincide.</td></tr>';
  };
  const mia = esMia(r);
  v.innerHTML = `<div class="panel"><div class="cabecera"><div><h2>Ronda ${esc(rondaTxt(r))} · presión</h2>
      <div class="sub">${fDia(r.inicio)} al ${fDia(r.fin)} · ${r.tipo === 'puntual' ? 'puntual' : 'completa'} · técnicos: ${r.tecnicos?.length ? esc(r.tecnicos.join(', ')) : 'todos'}</div></div>
      <div class="fila">${pestRonda('presion', r.id)}${chipRonda(r)}${volver('#/pruebas', 'Mis pruebas')}</div></div>
      ${r.estado === 'cerrada' ? '<div class="aviso info">Ronda cerrada: queda para consulta.</div>' : !mia ? '<div class="aviso">No está asignado a esta ronda: TRAZA no le dejará preparar sus tags dentro de ella (use «fuera de ronda»).</div>' : ''}
      ${r.estado === 'programada' ? '<div class="aviso">La ronda todavía no empieza.</div>' : ''}
      <div class="barra-av"><span style="width:${r.tags_total ? Math.round(100 * r.tags_probados / r.tags_total) : 0}%"></span></div>
      <div class="sub">Presión: ${r.tags_probados} de ${r.tags_total} tags probados · ${r.tags_aprobados} aprobados · ${r.n_por_aprobar} por aprobar</div>
      <div class="fila" style="margin-top:12px">
        <div class="fila" id="pestUnidad">${['', ...ug].map(u => `<button class="chico ${u === '' ? 'primario' : ''}" data-u="${esc(u)}">${esc(u || 'Todas')}</button>`).join('')}</div>
        <input type="search" id="buscaRonda" placeholder="Buscar tag, descripción, TG- o serie…" style="max-width:340px">
      </div></div>
    <div class="panel tabla"><table><thead><tr><th>Tag</th><th>Tipo</th><th>Sensor</th><th>En esta ronda</th><th></th></tr></thead><tbody id="tagsRonda"></tbody></table></div>
    <div id="pruebasRonda"></div>`;
  panelPruebas($('#pruebasRonda'), reg.filter(e => e.banco === 'presion' && deRonda(e, r)), 'Mis pruebas de presión en esta ronda', reg);
  $('#buscaRonda').oninput = e => { filtro = e.target.value; pintar(); };
  $('#buscaRonda').onkeydown = e => { if (e.key === 'Escape') { e.target.value = ''; filtro = ''; pintar(); } };
  $('#pestUnidad').onclick = e => { const b = e.target.closest('button'); if (!b) return; unidad = b.dataset.u; $('#pestUnidad').querySelectorAll('button').forEach(x => x.classList.toggle('primario', x === b)); pintar(); };
  pintar();
}

/* ================= Tags (cualquier tag de presión) ================= */
async function vTags(v) {
  const centrales = await api('/api/cp/centrales');
  v.innerHTML = `<div class="panel"><div class="cabecera"><h2>Tags de presión</h2><div class="fila">${pestBanco('presion', '#/tags', '#/tags/temperatura')}</div></div>
    <div class="fila"><select id="tCentral" style="max-width:200px"><option value="">Todas las centrales</option>${centrales.map(c => `<option>${esc(c.central)}</option>`).join('')}</select>
    <select id="tTipo" style="max-width:220px"><option value="">Todos los tipos</option><option value="transmisor">Transmisores 4-20 mA</option><option value="presostato">Presostatos</option>
      <option value="revisar">Por revisar (¿presostato?)</option><option value="no">No son presostatos</option></select>
    <input type="search" id="tBuscar" placeholder="Buscar tag, descripción, TG- o serie…" style="max-width:360px"></div>
    <div class="sub" style="margin-top:6px">Para un tag que no está en una de sus rondas en curso, la prueba queda «fuera de ronda» y pide el motivo.
      Los tags en bar son transmisores. Los que no tienen unidad pueden ser presostatos o transmisores: elija en «Tipo» lo que tiene instalado en campo.</div></div>
    <div class="panel tabla"><table><thead><tr><th>Tag</th><th>Central</th><th>Tipo</th><th>Estado</th><th></th></tr></thead><tbody id="tLista"><tr><td colspan="5" class="vacio">Cargando…</td></tr></tbody></table></div>`;
  let h;
  // 10-12-2026: el técnico elige el tipo de los candidatos (tags sin unidad): presostato o no; 11-12-2026: o transmisor 4-20 mA. Los tags en bar son siempre transmisores.
  const tipoDe = t => t.clase === 'transmisor' ? 'transmisor' : t.es_presostato === 1 ? 'presostato' : t.es_presostato === 0 ? 'no' : 'revisar';
  const celdaTipo = t => t.clase === 'transmisor' && !t.clase_manual ? 'Transmisor 4-20 mA' : `<select class="selTipo" data-tid="${esc(t.tid)}" style="max-width:190px">
      <option value="" ${t.es_presostato == null && !t.clase_manual ? 'selected' : ''}>Tipo sin revisar</option><option value="1" ${t.es_presostato === 1 ? 'selected' : ''}>Presostato</option><option value="t" ${t.clase_manual === 'transmisor' ? 'selected' : ''}>Transmisor 4-20 mA</option>
      ${t.es_presostato === 0 ? '<option value="0" selected>No es presostato</option>' : ''}</select>`;   // 11-12-2026: el técnico elige presostato o transmisor; «No es presostato» solo se muestra si ya estaba así
  const fila = t => `<tr data-tid="${esc(t.tid)}"><td><b>${esc(t.tag)}</b><div class="sub">${esc(t.tid)} · ${esc(t.descripcion || '')}</div></td>
      <td>${esc(t.central || '')}${t.unidad_gen ? ' ' + esc(t.unidad_gen) : ''}</td><td>${celdaTipo(t)}</td><td>${esc(t.estado_cp)}</td>
      <td style="text-align:right">${tipoDe(t) === 'transmisor' || tipoDe(t) === 'presostato' ? `<button onclick="irA('#/preparar/${t.tid}')">Preparar</button>` : ''}</td></tr>`;
  const buscar = async () => {
    const c = $('#tCentral').value, q = $('#tBuscar').value.trim(), ti = $('#tTipo').value;
    // 09-12-2026: al entrar se muestran todos los tags; la central y la búsqueda solo filtran.
    const tags = (await api(`/api/cp/tags?central=${encodeURIComponent(c)}&q=${encodeURIComponent(q)}`)).filter(t => !ti || tipoDe(t) === ti);
    $('#tLista').innerHTML = tags.length ? tags.map(fila).join('') : '<tr><td colspan="5" class="vacio">Ningún tag de presión coincide.</td></tr>';
  };
  $('#tLista').onchange = async e => {
    const s = e.target.closest('.selTipo'); if (!s) return;
    const tid = s.dataset.tid, tr = s.value === 't', val = s.value === '' || tr ? null : s.value === '1';
    s.disabled = true;
    try {
      const t = await api(`/api/cp/tags/${encodeURIComponent(tid)}/presostato`, { method: 'PUT', json: tr ? { transmisor: true } : { es_presostato: val } });
      s.closest('tr').outerHTML = fila(t);
      toast(tr ? `${t.tag}: marcado como transmisor 4-20 mA. Ya puede prepararlo.` : val === true ? `${t.tag}: marcado como presostato. Ya puede prepararlo.` : val === false ? `${t.tag}: no es presostato.` : `${t.tag}: vuelve a «sin revisar».`);
    } catch (x) { toast(x.message, true); s.disabled = false; await buscar(); }
  };
  $('#tCentral').onchange = buscar; $('#tTipo').onchange = buscar; $('#tBuscar').oninput = () => { clearTimeout(h); h = setTimeout(buscar, 300); };
  await buscar();
}

/* ================= Preparar (ficha del sensor + ronda) ================= */
async function reducirFoto(archivo) {
  return fotoHorizontal(await createImageBitmap(archivo));
}
/* Foto para la ficha: máx. 1600 px y SIEMPRE horizontal (decisión del usuario, 15-12-2026): si viene vertical se gira 90° a la
   derecha antes de guardarla (y antes de calcular su huella), así sale horizontal en todos los informes. */
function fotoHorizontal(img, w0 = img.width, h0 = img.height) {
  const k = Math.min(1, 1600 / Math.max(w0, h0)), w = Math.round(w0 * k), h = Math.round(h0 * k), vertical = h0 > w0 * 1.15;
  const c = document.createElement('canvas'); c.width = vertical ? h : w; c.height = vertical ? w : h;
  const g = c.getContext('2d'); if (vertical) { g.translate(c.width, 0); g.rotate(Math.PI / 2); }
  g.drawImage(img, 0, 0, w, h);
  return c.toDataURL('image/jpeg', 0.85);
}
async function vPreparar(v, tid) {
  const q = params(), rondaParam = q.get('ronda');
  const [cfg, rondas, patrones, ag] = await Promise.all([api(`/api/cp/tags/${encodeURIComponent(tid)}/configuracion`), api('/api/cp/rondas'), api('/api/cp/patrones'), api('/api/754/estado')]);
  // Rondas en curso de la central asignadas al técnico que incluyen este tag.
  const candidatas = [];
  for (const r of rondas.filter(r => r.central === cfg.central && (r.estado === 'en_curso' || r.estado === 'atrasada') && esMia(r))) {
    try { const d = await api(`/api/cp/rondas/${r.id}`); if (d.tags.some(t => t.tid === cfg.tid)) candidatas.push(r); } catch { }
  }
  const s = cfg.sensor || {}, p = cfg.presostato || {};
  const serie754 = ag.estado?.instrumento?.serie;
  const activos = patrones.filter(x => x.activo === 1);
  const fotos = [];
  v.innerHTML = `<div class="panel"><div class="cabecera"><div><h2>Preparar · ${esc(cfg.tag)}</h2><div class="sub">${esc(cfg.tid)} · ${esc(cfg.central || '')} ${esc(cfg.unidad_gen || '')} · ${esc(cfg.descripcion || '')}</div></div>
      ${rondaParam ? volver(rutaRonda(rondaParam, 'presion'), 'La ronda') : volverAnterior('#/tags', 'Tags')}</div>
    ${cfg.listo ? '' : `<div class="aviso mal"><b>Este tag todavía no se puede probar:</b><ul>${cfg.faltan.map(f => `<li>${esc(f)}</li>`).join('')}</ul>Complete los datos en Gestor CP (TRAZA → Verificaciones de presión).</div>`}
    <dl class="datos">
      <dt>Tipo</dt><dd>${esc(TIPO[cfg.tipo] || cfg.tipo)}</dd>
      <dt>Sensor</dt><dd>${cfg.sensor ? esc([s.marca, s.modelo].filter(Boolean).join(' ') || 'Sin marca ni modelo') + (s.serie ? ' · S/N ' + esc(s.serie) : ' · sin serie') : '—'}</dd>
      ${cfg.tipo === 'transmisor' ? `<dt>Rango técnico</dt><dd>${rangoTxt(s.rango_min, s.rango_max)} → 4-20 mA <span class="sub">(la prueba se basa en este)</span></dd>
        <dt>Rango de operación</dt><dd>${s.operacion_min != null && s.operacion_max != null ? rangoTxt(s.operacion_min, s.operacion_max) : `— <span class="sub">(regístrelo con «Actualizar datos del sensor»)</span>`}</dd>
        <dt>Lazo 4-20 mA</dt><dd>${s.lazo_754 === false ? 'Fuente propia del transmisor: el 754 solo mide los mA' : 'Lo alimenta el 754 (24 V)'}</dd>
        <dt>Tolerancia</dt><dd>${cfg.tolerancia_pct != null ? '± ' + cfg.tolerancia_pct + ' % del alcance' : '—'}</dd>
        <dt>Puntos</dt><dd>${cfg.plantilla ? esc(cfg.plantilla.nombre) + ': ' + cfg.plantilla.puntos.map(x => +(x * 100).toFixed(1) + ' %').join(' → ')
          + (s.rango_min != null && s.rango_max != null ? `<div class="sub">${cfg.plantilla.puntos.map(x => +(s.rango_min + x * (s.rango_max - s.rango_min)).toFixed(3)).join(' → ')} bar</div>` : '') : '—'}</dd>`
      : `<dt>Disparo</dt><dd>${p.punto_disparo ?? '—'} bar ${p.sube === false ? '(al bajar)' : '(al subir)'} · ± ${p.tolerancia ?? '—'} bar · ${p.normal_cerrado ? 'NC' : 'NA'}</dd>
        <dt>Banda muerta</dt><dd>${p.banda_min ?? '—'} a ${p.banda_max ?? '—'} bar</dd>`}
      <dt>Fases</dt><dd>${cfg.fases.map(f => esc(FASE[f])).join(' y ')}${s.ajustable ? ' (sensor ajustable)' : ''}</dd>
    </dl>
    ${YO?.tecnico !== false ? `<div class="fila" style="margin-top:10px">
      <button type="button" id="bEdSensor">${cfg.sensor ? 'Actualizar datos del sensor…' : 'Registrar datos del sensor…'}</button>
      ${cfg.tipo === 'transmisor' && cfg.sensor ? '<button type="button" id="bPuntos">Cambiar puntos…</button>' : ''}</div>` : ''}</div>
    <form id="fPrep" class="panel">
      <h3>1. Ronda</h3>
      ${candidatas.length ? candidatas.map((r, i) => `<label style="color:inherit;font-size:14px"><input type="radio" name="ronda" value="${r.id}" ${(rondaParam ? String(r.id) === rondaParam : i === 0) ? 'checked' : ''}> ${esc(rondaTxt(r))} <span class="sub">(${fDia(r.inicio)} al ${fDia(r.fin)})</span></label>`).join('') : '<div class="sub">El tag no está en ninguna de sus rondas en curso.</div>'}
      <label style="color:inherit;font-size:14px"><input type="radio" name="ronda" value="fuera" ${!candidatas.length ? 'checked' : ''}> Fuera de ronda</label>
      <div id="motivoFuera" ${candidatas.length ? 'hidden' : ''}><label>Motivo (obligatorio fuera de ronda)</label><input type="text" name="motivo" maxlength="500" placeholder="Por ejemplo: sensor cambiado por falla, pedido de operación…"></div>
      <h3>2. Ficha del sensor</h3>
      <label>Observaciones (estado físico, conexión, rosca, daños)</label>
      <div class="fila"><textarea name="obs" maxlength="2000" style="flex:1"></textarea><button type="button" id="sinObs">Sin observaciones</button></div>
      <label style="margin-top:8px">Fotos (de 1 a 3)</label>
      <div class="fotos" id="fotos"></div>
      <div class="fila" style="margin-top:6px"><input type="file" id="archFoto" accept="image/*" capture="environment" multiple hidden><button type="button" onclick="$('#archFoto').click()">Agregar foto…</button></div>
      <h3>3. Patrones</h3>
      ${activos.length ? activos.map(x => `<label style="color:inherit;font-size:14px"><input type="checkbox" name="pat" value="${x.id}" ${x.estado === 'vencido' ? 'data-vencido="1"' : ''} ${serie754 && x.serie === serie754 ? 'checked' : ''}>
          ${patronTxt(x)} ${x.estado === 'vencido' ? chip('vencido', 'Vencido ' + fDia(x.vence)) : x.estado === 'por_vencer' ? chip('por_vencer', 'Vence ' + fDia(x.vence)) : ''}</label>`).join('')
        : '<div class="aviso">Gestor CP no tiene patrones registrados. Regístrelos (754, módulo 750P) para que la prueba quede trazable.</div>'}
      <h3>4. Modo</h3>
      <label style="color:inherit;font-size:14px"><input type="checkbox" name="simulada"> Práctica (simulada): no se escribe en el 754 y la prueba no se aprueba</label>
      <div class="msg-error" id="prepErr"></div>
      <div class="acciones"><button class="primario" ${cfg.listo ? '' : 'disabled'}>Crear trabajo</button></div>
    </form>`;
  // 10-12-2026: el sensor y los puntos se ajustan aquí mismo (se guardan en TRAZA) y la vista se vuelve a cargar con la configuración nueva.
  const recargar = () => navegar();
  // 28-12-2026: datos del sensor en el tag (completos: la configuración trae solo lo que usa la prueba).
  $('#bEdSensor')?.addEventListener('click', () => cp('tags/' + enc(cfg.tid)).then(d => formSensorCp(d.sensor, cfg, recargar)).catch(e => toast(e.message, true)));
  $('#bPuntos')?.addEventListener('click', () => puntosCp(cfg, recargar).catch(e => toast(e.message, true)));
  const f = $('#fPrep');
  f.querySelectorAll('input[name=ronda]').forEach(x => x.onchange = () => { $('#motivoFuera').hidden = f.ronda.value !== 'fuera'; });
  $('#sinObs').onclick = () => { f.obs.value = 'Sin observaciones'; };
  const pintarFotos = () => { $('#fotos').innerHTML = fotos.map((d, i) => `<figure><img src="${d}" alt="Foto ${i + 1}"><button type="button" class="chico" data-i="${i}">✕</button></figure>`).join('') || '<div class="sub">Sin fotos.</div>'; };
  $('#fotos').onclick = e => { const b = e.target.closest('button'); if (b) { fotos.splice(+b.dataset.i, 1); pintarFotos(); } };
  $('#archFoto').onchange = async e => {
    for (const a of e.target.files) { if (fotos.length >= 3) { toast('Máximo 3 fotos.', true); break; } try { fotos.push(await reducirFoto(a)); } catch { toast('No se pudo leer la imagen.', true); } }
    e.target.value = ''; pintarFotos();
  };
  pintarFotos();
  f.onsubmit = async ev => {
    ev.preventDefault(); $('#prepErr').textContent = '';
    const fuera = f.ronda.value === 'fuera', sim = f.simulada.checked;
    const pats = [...f.querySelectorAll('input[name=pat]:checked')];
    if (!sim && pats.some(x => x.dataset.vencido)) { $('#prepErr').textContent = 'Hay un patrón vencido elegido: no sirve para una prueba real.'; return; }
    if (!sim && !pats.length && !confirm('No eligió ningún patrón. La prueba quedará sin trazabilidad al 754 y al módulo. ¿Continuar?')) return;
    try {
      const t = await api('/api/presion/trabajos', { json: {
        tid: cfg.tid, rondaId: fuera ? null : Number(f.ronda.value), fueraRonda: fuera && !(sim && !f.motivo.value.trim()), motivoFueraRonda: fuera ? f.motivo.value.trim() : null,
        simulada: sim, patrones: pats.map(x => Number(x.value)), ficha: { observaciones: f.obs.value.trim(), fotos: fotos.map(d => ({ mime: 'image/jpeg', datos: d })) } } });
      toast('Trabajo preparado. Cárguelo al 754 desde el banco.');
      irA('#/banco');
    } catch (e) { $('#prepErr').textContent = e.message; }
  };
}

/* ================= Banco Presión ================= */
async function vBanco(v) {
  const verTodos = params().get('todos') === '1';
  const [trab, ag, lect, reg] = await Promise.all([api('/api/presion/trabajos' + (verTodos ? '?todos=true' : '')), api('/api/754/estado'), api('/api/presion/lectura'), api('/api/registro')]);
  const prep = trab.filter(t => t.estado === 'preparado'), carg = trab.filter(t => t.estado === 'cargado'), otros = trab.filter(t => t.estado === 'cerrado' || t.estado === 'anulado');
  const e = ag.estado, ins = e?.instrumento;
  const filaT = (t, check) => `<tr>${check ? `<td><input type="checkbox" class="selCarga" value="${t.id}" data-sim="${t.simulada ? 1 : 0}"></td>` : ''}
      <td><a href="#/trabajo/${t.id}"><b>${esc(t.tag)}</b></a><div class="sub">${esc(TIPO[t.tipo])} · ${esc(t.sensor)}</div></td>
      <td><code>${esc(t.nombreEn754)}</code></td><td>${t.fueraRonda ? 'Fuera de ronda' : esc(t.ronda || (t.simulada ? '—' : ''))}</td>
      <td>${chipTrab(t)}${t.pruebas.length ? ` <span class="sub">${t.pruebas.length} prueba(s)</span>` : ''}</td><td class="sub">${fFecha(t.cargado || t.creado)}</td>
      <td style="text-align:right">${t.estado === 'cerrado' || t.estado === 'anulado' ? `<a class="boton" href="#/trabajo/${t.id}">Abrir</a>` : botonTrab(t)}</td></tr>`;
  // 28-12-2026: el botón dice lo que toca hacer. Cuando TRAZA recibe la última prueba, el trabajo se termina solo y sale de la lista.
  const botonTrab = t => {
    const s = siguienteTrab(t, reg);
    return s.prueba ? `<a class="boton primario" href="#/prueba/${s.prueba}">Revisar y enviar</a>`
      : `<a class="boton${t.estado === 'cargado' ? ' primario' : ''}" href="#/trabajo/${t.id}">${s.texto}</a>`;
  };
  v.innerHTML = `<div class="panel"><div class="cabecera"><h2>Banco Presión · Fluke 754</h2>
      <div class="fila"><button onclick="irRondaEnCurso('presion')" title="Abre su ronda en curso (Mis pruebas, pestaña Presión)">Seleccionar tag…</button><a class="boton" href="#/banco${verTodos ? '' : '?todos=1'}">${verTodos ? 'Solo abiertos' : 'Ver terminados'}</a></div></div>
    ${!ag.conectado ? `<div class="aviso mal">Agente del 754 sin conexión: ${esc(ag.error)}<br>Para trabajar con el 754, inicie <code>TrazaEstacion\\Agente754\\iniciar.ps1</code>. La práctica (simulada) funciona sin él.</div>`
      : `<div class="aviso ${e.ocupado ? '' : 'ok'}">Agente listo${e.ocupado ? ` (ocupado: ${esc(e.operacion)})` : ''}${ins ? ` · último 754: <b>${esc(ins.modelo)} S/N ${esc(ins.serie)}</b> (firmware ${esc(ins.firmware)})` : ' · todavía no se identificó el 754'}</div>`}
    <div class="sub">Flujo: <b>1</b> preparar el tag (ficha) → <b>2</b> cargar las tareas al 754 → <b>3</b> probar en el 754 → <b>4</b> leer los resultados → <b>5</b> registrar, revisar y enviar.</div></div>
    <div class="panel"><div class="cabecera"><h3 style="margin:0">Preparados (falta cargarlos al 754)</h3><button class="primario" id="bCargar" ${prep.length ? '' : 'disabled'}>Cargar al 754</button></div>
      ${prep.length ? `<table><thead><tr><th><input type="checkbox" id="selTodos"></th><th>Tag</th><th>En el 754</th><th>Ronda</th><th>Estado</th><th>Fecha</th><th></th></tr></thead><tbody>${prep.map(t => filaT(t, true)).join('')}</tbody></table>`
        : '<div class="vacio">No hay trabajos preparados.</div>'}
      <div class="sub" style="margin-top:6px">Al cargar, el agente respalda primero la memoria del 754. Bajar tareas <b>borra los resultados</b> que tenga el 754: si los hay, se le mostrará cuáles antes.</div></div>
    <div class="panel"><div class="cabecera"><h3 style="margin:0">En el 754 (probar y registrar)</h3><button id="bLeer" ${ag.conectado ? '' : 'disabled'}>Leer resultados del 754</button></div>
      ${carg.length ? `<table><thead><tr><th>Tag</th><th>En el 754</th><th>Ronda</th><th>Estado</th><th>Cargado</th><th></th></tr></thead><tbody>${carg.map(t => filaT(t, false)).join('')}</tbody></table>` : '<div class="vacio">No hay tareas cargadas.</div>'}</div>
    <div class="panel" id="pLectura">${pintarLectura(lect, trab)}</div>
    ${otros.length ? `<div class="panel"><h3>Terminados y anulados</h3><table><thead><tr><th>Tag</th><th>En el 754</th><th>Ronda</th><th>Estado</th><th>Fecha</th><th></th></tr></thead><tbody>${otros.map(t => filaT(t, false)).join('')}</tbody></table></div>` : ''}`;
  $('#selTodos')?.addEventListener('change', ev => document.querySelectorAll('.selCarga').forEach(x => x.checked = ev.target.checked));
  $('#bCargar').onclick = () => cargar([...document.querySelectorAll('.selCarga:checked')].map(x => x.value));
  $('#bLeer').onclick = async ev => {
    ev.target.disabled = true; ev.target.textContent = 'Leyendo el 754…';
    try { const l = await api('/api/presion/leer', { method: 'POST' }); toast(`Lectura: ${l.resultados.length} resultado(s), ${l.tareas.length} tarea(s).`); navegar(); }
    catch (e) { toast(e.message, true); ev.target.disabled = false; ev.target.textContent = 'Leer resultados del 754'; }
  };
}
function pintarLectura(l, trab) {
  if (!l) return '<h3>Última lectura del 754</h3><div class="vacio">Todavía no se leyeron resultados.</div>';
  const porId = new Map(trab.map(t => [t.id, t]));
  return `<h3>Última lectura del 754 · ${esc(l.instrumento?.modelo || '')} S/N ${esc(l.instrumento?.serie || '')} · ${fFecha(l.fecha)}</h3>
    <div class="sub">Tareas en el 754: ${l.tareas.map(x => `<code>${esc(x)}</code>`).join(' ') || '—'}${l.respaldo ? ` · respaldo: <code>${esc(l.respaldo)}</code>` : ''}</div>
    ${l.resultados.length ? `<table style="margin-top:8px"><thead><tr><th>Resultado</th><th>Fecha</th><th>Tipo</th><th>Trabajo</th><th>Valores</th><th>En esta PC</th><th></th></tr></thead><tbody>${l.resultados.map(r => {
      const t = porId.get(r.trabajo);
      return `<tr><td>${esc(r.nombre)}<div class="sub">${esc(r.claves.filter(c => c !== r.nombre).join(' · '))}</div></td><td>${esc(r.fecha)}</td><td>${esc(r.tipo)}</td>
        <td>${t ? `<a href="#/trabajo/${t.id}">${esc(t.tag)}</a>` : '<span class="sub">Sin trabajo</span>'}</td>
        <td>${r.presostato ? `disparo ${fNum(r.presostato.disparo)} · reposición ${fNum(r.presostato.reposicion)} ${esc(r.presostato.unidad || '')}` : '<span class="sub">Ver en el 754</span>'}</td>
        <td>${r.prueba ? `<a href="#/prueba/${r.prueba}">${esc(EST_REG[r.estado_prueba] || r.estado_prueba)}</a>` : '<span class="chip aviso">Sin registrar</span>'}</td>
        <td style="text-align:right">${t && !r.prueba ? `<a class="boton" href="#/trabajo/${t.id}?r=${r.indice}">Registrar</a>` : ''}</td></tr>`;
    }).join('')}</tbody></table>` : '<div class="vacio">El 754 no tiene resultados.</div>'}`;
}
// 10-12-2026: la tarea ya está en el 754 con el mismo nombre (por ejemplo, se anuló el trabajo y se preparó otra vez).
function dialogoReemplazar(msg, reintentar) {
  dialogo('La tarea ya está en el 754', `<div class="aviso">${esc(msg.replace(/ Puede reemplazarla.*$/, ''))}</div>
    <p>Al reemplazarla se quita la tarea vieja del 754 y se baja la nueva, con la configuración actual del sensor. Las demás tareas del 754 se conservan.</p>
    <div class="sub">Si ya hizo una prueba con la tarea vieja, guárdela en el 754 y léala antes: bajar tareas borra los resultados del 754 (se le avisará si hay).</div>`,
    { ok: 'Reemplazar y cargar', alAceptar: async () => { setTimeout(reintentar); } });
}
async function cargar(ids, aceptar = false, reemplazar = false) {
  if (!ids.length) { toast('Marque los trabajos que va a cargar.', true); return; }
  const sim = [...document.querySelectorAll('.selCarga:checked')].every(x => x.dataset.sim === '1');
  if (!aceptar && !reemplazar && !sim && !confirm(`Se van a bajar ${ids.length} tarea(s) al 754. El agente respalda antes la memoria. ¿Continuar?`)) return;
  const b = $('#bCargar'); if (b) { b.disabled = true; b.textContent = 'Cargando… (puede tardar unos minutos)'; }
  try {
    const r = await api('/api/presion/cargar', { json: { ids, aceptarBorrarResultados: aceptar, reemplazar } });
    toast(r.simulado ? 'Práctica: tareas armadas (no se escribió en el 754).' + (r.aviso ? ' ' + r.aviso : '') : r.verificado ? 'Tareas cargadas y verificadas en el 754.' : 'Tareas bajadas, pero no se pudo verificar que estén en el 754: revíselo.', !r.simulado && !r.verificado);
    navegar();
  } catch (e) {
    if (e.status === 409 && e.datos?.hay_resultados) {
      const rs = e.datos.resultados || [];
      const sinReg = rs.filter(x => !x.prueba), sinEnv = rs.filter(x => x.prueba && x.estado_prueba !== 'recibida');
      dialogo('El 754 tiene resultados', `<div class="aviso mal">${esc(e.message)}</div>
        ${rs.length ? `<table><thead><tr><th>Resultado</th><th>Fecha</th><th>En esta PC</th></tr></thead><tbody>${rs.map(x => `<tr><td>${esc(x.nombre)}</td><td>${esc(x.fecha)}</td><td>${x.prueba ? esc(EST_REG[x.estado_prueba] || x.estado_prueba) : '<b class="mal-txt">Sin registrar</b>'}</td></tr>`).join('')}</tbody></table>`
          : '<div class="sub">Lea los resultados del 754 para ver cuáles ya quedaron registrados.</div>'}
        ${sinReg.length || sinEnv.length ? `<div class="aviso">${sinReg.length} sin registrar y ${sinEnv.length} registrados pero todavía sin llegar a TRAZA. Lo recomendable es registrarlos y enviarlos antes de cargar.</div>` : ''}
        <label style="color:inherit;font-size:14px;margin-top:10px"><input type="checkbox" name="acepto" required> Entiendo que se borran del 754 (quedan respaldados en la PC).</label>`,
        { ok: 'Borrar y cargar', alAceptar: async fd => { if (!fd.get('acepto')) throw new Error('Marque la confirmación.'); setTimeout(() => cargar(ids, true, reemplazar)); } });
    } else if (e.status === 409 && e.datos?.ya_existe) dialogoReemplazar(e.message, () => cargar(ids, aceptar, true));
    else toast(e.message, true);
    if (b) { b.disabled = false; b.textContent = 'Cargar al 754'; }
  }
}

/* ================= Trabajo: registrar la prueba ================= */
function calcPuntos(t, filas) {
  const s = t.config.sensor || {}, mn = s.rango_min, mx = s.rango_max, tol = t.config.tolerancia_pct;
  // Sin sentido: se deduce del orden de los puntos (igual que Gestor CP).
  let ant = null, sen = 'sube';
  filas = filas.map(f => { const pct = f.nominal_pct ?? (f.presion == null ? null : 100 * (f.presion - mn) / (mx - mn));
    if (!f.sentido && ant != null && pct != null) sen = pct > ant + 1e-9 ? 'sube' : pct < ant - 1e-9 ? 'baja' : sen;
    if (pct != null) ant = pct; return { ...f, nominal_pct: pct ?? 0, sentido: f.sentido || sen }; });
  const r = filas.map(f => {
    const esp = f.presion == null || isNaN(f.presion) ? null : 4 + 16 * (f.presion - mn) / (mx - mn);
    const err = esp == null || f.salida == null || isNaN(f.salida) ? null : (f.salida - esp) / 16 * 100;
    return { ...f, esp, err, cumple: err == null || tol == null ? null : Math.abs(err) <= tol + 1e-9 };
  });
  let hist = null;
  const grupos = {};
  r.filter(x => x.err != null).forEach(x => (grupos[x.nominal_pct.toFixed(1)] ??= []).push(x));
  Object.values(grupos).forEach(g => { const su = g.filter(x => x.sentido === 'sube').pop(), ba = g.filter(x => x.sentido === 'baja').pop(); if (su && ba) hist = Math.max(hist ?? 0, Math.abs(su.err - ba.err)); });
  const con = r.filter(x => x.err != null);
  const resultado = !con.length || tol == null ? 'sin_veredicto' : con.every(x => x.cumple) ? 'cumple' : 'no_cumple';
  return { filas: r, hist, resultado, errMax: con.length ? con.map(x => x.err).sort((a, b) => Math.abs(b) - Math.abs(a))[0] : null };
}
async function vTrabajo(v, id) {
  const [t, lect, reg] = await Promise.all([api(`/api/presion/trabajos/${id}`), api('/api/presion/lectura'), api('/api/registro')]);
  const c = t.config, s = c.sensor || {}, pp = c.presostato || {};
  const mias = reg.filter(e => e.trabajoId === t.id);
  const resultados = (lect?.resultados || []).filter(r => !r.prueba);
  const rParam = params().get('r');
  const sugerido = rParam != null ? resultados.find(r => String(r.indice) === rParam) : resultados.find(r => r.trabajo === t.id);
  const fases = c.fases, faseSig = fases.find(f => !mias.some(e => e.fase === f && e.estado !== 'descartada')) || fases[fases.length - 1];
  const abierto = t.estado === 'preparado' || t.estado === 'cargado';
  const sig = siguienteTrab(t, reg);
  const pasos = [['Preparado', true], ['En el 754', t.estado !== 'preparado'], ['Resultado registrado', mias.length > 0], ['Enviado', mias.some(e => e.estado === 'recibida')]];
  // Puntos de la plantilla en el orden de la prueba (el sentido sale del orden, igual que en Gestor CP).
  const fr = c.plantilla?.puntos || [0, .25, .5, .75, 1, .75, .5, .25, 0];
  let prev = null, sent = 'sube';
  const base0 = fr.map((x, i) => { if (prev != null) sent = x > prev + 1e-9 ? 'sube' : x < prev - 1e-9 ? 'baja' : sent; prev = x; return { n: i + 1, sentido: sent, nominal_pct: x * 100, nominal: s.rango_min + x * (s.rango_max - s.rango_min) }; });
  // Filas de la tabla: las de la plantilla, o las que guardó el 754 si su resultado trae otros puntos (10-12-2026).
  let base = base0;
  const filaHtml = (b, i) => `<tr data-i="${i}"><td>${b.n}</td><td>${b.sentido === 'sube' ? '↑ sube' : '↓ baja'}</td><td class="num">${+b.nominal_pct.toFixed(1)}</td><td class="num">${fNum(b.nominal, 4)}</td>
            <td class="num"><input type="text" inputmode="decimal" name="p${i}"></td><td class="num"><input type="text" inputmode="decimal" name="s${i}"></td>
            <td class="num" data-c="esp">—</td><td class="num" data-c="err">—</td><td data-c="ok"></td></tr>`;

  v.innerHTML = `<div class="panel"><div class="cabecera"><div><h2>${esc(t.tag)} ${chipTrab(t)}</h2>
      <div class="sub">${t.numeroLibre ? `Prueba libre (sensor sin tag) · ${esc(t.descripcionLibre || '')}${t.asociacion ? ' · asociada a <b>' + esc(t.asociacion.tag) + '</b>' : ' · sus pruebas quedan en esta PC hasta asociarlas a un tag'}` : `${esc(t.tid)} · ${esc(t.central || '')} ${esc(t.unidadGen || '')} · ${esc(t.descripcion || '')}`}</div></div>${volverAnterior('#/banco', 'Banco Presión')}</div>
    <div class="pasos">${pasos.map(([n, h], i) => `<span class="${h ? 'hecho' : pasos.findIndex(x => !x[1]) === i ? 'actual' : ''}">${i + 1}. ${n}</span>`).join('')}</div>
    <dl class="datos">
      <dt>Sensor</dt><dd>${esc(t.sensor)} · ${esc(TIPO[t.tipo])}</dd>
      ${t.tipo === 'transmisor' ? `<dt>Rango · tolerancia</dt><dd>${rangoTxt(s.rango_min, s.rango_max)} · ± ${c.tolerancia_pct ?? '—'} % del alcance</dd>` : `<dt>Disparo</dt><dd>${pp.punto_disparo} bar ± ${pp.tolerancia ?? '—'} · banda ${pp.banda_min ?? '—'} a ${pp.banda_max ?? '—'} bar</dd>`}
      <dt>Tarea en el 754</dt><dd><code>${esc(t.nombreEn754)}</code>${t.cargado ? ` · cargada ${fFecha(t.cargado)}${t.serie754 ? ' en ' + esc(t.serie754) : ''}` : ' · todavía no se carga'}</dd>
      <dt>Ronda</dt><dd>${t.fueraRonda ? `Fuera de ronda: ${esc(t.motivoFueraRonda)}` : esc(t.ronda || '—')}</dd>
      <dt>Ficha</dt><dd>${esc(t.observaciones)}<div class="fotos" style="margin-top:6px">${t.fotos.map(f => `<a href="/api/presion/trabajos/${t.id}/fotos/${f.n}" target="_blank"><img src="/api/presion/trabajos/${t.id}/fotos/${f.n}" alt="Foto ${f.n}"></a>`).join('')}</div></dd>
      <dt>Patrones</dt><dd>${(t.patronesInfo || []).map(p => `${esc(p.descripcion || TIPO_PATRON[p.tipo] || p.tipo)} (S/N ${esc(p.serie)})`).join(" · ") || "—"}</dd>
      <dt>Preparó</dt><dd>${esc(t.tecnicoNombre || t.tecnico || '')} · ${fFecha(t.creado)}</dd>
    </dl>
    ${t.estado === 'preparado' ? `<div class="aviso info">Falta cargar la tarea al 754. <button class="primario chico" id="bCargarUno">Cargar este trabajo</button></div>` : ''}
    ${t.estado === 'cargado' && !t.simulada ? `<div class="aviso info">En el 754: Tareas → <code>${esc(t.nombreEn754)}</code>. Conecte el módulo 750P, la bomba y el sensor${t.tipo === 'transmisor' ? (s.lazo_754 === false ? ' (el transmisor tiene su propia fuente: el 754 solo mide los mA)' : ' (el 754 alimenta el lazo, 24 V: si arriba no aparece LOOP, habilite «Alimentación bucle» en el SETUP del 754)') : ''}, haga la prueba y guárdela. Luego lea los resultados.</div>` : ''}
    ${t.estado === 'anulado' ? `<div class="aviso">Anulado: ${esc(t.motivoAnulado)}</div>` : ''}
    ${t.estado === 'cerrado' ? `<div class="aviso ok">${t.cierreAutomatico ? 'TRAZA recibió la prueba: el trabajo se terminó solo' : 'Trabajo terminado'}${t.cerrado ? ` el ${fFecha(t.cerrado)}` : ''}. Si la revisión técnica la rechaza, prepare un trabajo nuevo para repetirla.</div>` : ''}
    ${abierto && sig.prueba ? `<div class="aviso info">La prueba está registrada pero todavía no llegó a TRAZA. <a class="boton primario chico" href="#/prueba/${sig.prueba}">Revisar y enviar</a></div>` : ''}
    ${abierto && mias.some(e => e.estado !== 'descartada') && !sig.prueba ? `<div class="aviso info"><b>${sig.texto === 'Registrar As-left' ? 'Falta la As-left (cómo se dejó).' : 'Falta otra prueba.'}</b> Regístrela abajo; el trabajo se termina solo cuando TRAZA la reciba.
      Si no hará más pruebas, <button class="primario chico" id="bCerrar">Terminar trabajo</button></div>` : ''}
    ${mias.length ? `<h3>Pruebas de este trabajo</h3><table><thead><tr><th>Fase</th><th>Fecha</th><th>Captura</th><th>Resultado</th><th>Envío</th></tr></thead><tbody>${mias.map(e => `<tr class="clic" onclick="irA('#/prueba/${e.id}')">
      <td>${esc(FASE[e.fase] || e.fase)}</td><td>${fFecha(e.inicio)}</td><td>${e.captura === '754' ? 'Del 754' : 'A mano'}</td><td>${chipRes(e.resultado)}</td><td>${chipReg(e)}</td></tr>`).join('')}</tbody></table>` : ''}
    ${abierto ? `<div class="acciones" style="justify-content:flex-end"><button class="peligro" id="bAnular" title="Para un trabajo que no se hará">Anular trabajo…</button></div>` : ''}
    </div>
    ${abierto && !sig.prueba ? `<form class="panel" id="fRes"><h2>${sig.texto === 'Registrar As-left' ? 'Registrar la As-left' : 'Registrar resultado'}</h2>
      ${t.estado === 'preparado' ? '<div class="aviso">El trabajo no está cargado en el 754: el resultado se registrará a mano.</div>' : ''}
      <div class="campos">
        <div><label>Fase</label><select name="fase">${fases.map(f => `<option value="${f}" ${f === faseSig ? 'selected' : ''}>${esc(FASE[f])}</option>`).join('')}</select></div>
        <div><label>Resultado del 754</label><select name="r754"><option value="">Captura manual (leyendo la pantalla del 754)</option>
          ${resultados.map(r => `<option value="${r.indice}" ${sugerido?.indice === r.indice ? 'selected' : ''}>${esc(r.nombre)} · ${esc(r.fecha)}${r.trabajo === t.id ? ' (esta tarea)' : r.trabajo ? ' (otra tarea)' : ''}</option>`).join('')}</select>
          ${lect ? `<div class="sub">Última lectura: ${fFecha(lect.fecha)}</div>` : '<div class="sub">Todavía no se leyó el 754 (Banco → Leer resultados).</div>'}</div>
      </div>
      ${t.tipo === 'transmisor' ? `
        <div class="aviso info" id="avisoCaptura">Escriba, para cada punto, la presión que midió el módulo del 754 y la corriente que leyó (mA), tal como las muestra el 754 en el resultado.</div>
        <table class="puntos"><thead><tr><th>N.º</th><th>Sentido</th><th class="num">% rango</th><th class="num">Nominal (bar)</th><th class="num">Presión aplicada (bar)</th><th class="num">Corriente medida (mA)</th>
          <th class="num">Esperada (mA)</th><th class="num">Error (% alcance)</th><th></th></tr></thead>
          <tbody>${base.map(filaHtml).join('')}</tbody></table>
        <div class="fila" style="margin-top:8px"><button type="button" id="bNominal">Copiar la presión nominal</button>${t.simulada ? '<button type="button" id="bSimular">Llenar con valores simulados</button>' : ''}
          <span id="resumenCalc" class="sub"></span></div>`
      : `<div class="campos" style="margin-top:10px">
          <div><label>Presión de disparo (bar)</label><input type="text" inputmode="decimal" name="disparo"></div>
          <div><label>Presión de reposición (bar)</label><input type="text" inputmode="decimal" name="reposicion"></div>
        </div>${t.simulada ? '<div class="fila" style="margin-top:8px"><button type="button" id="bSimular">Llenar con valores simulados</button></div>' : ''}
        <div id="resumenCalc" class="sub" style="margin-top:6px"></div>`}
      <div class="msg-error" id="resErr"></div>
      <div class="acciones"><button class="primario">Guardar prueba</button></div>
      <div class="sub">Se guarda en esta PC (JSON y Excel) como «sin enviar». Después la revisa, escribe sus observaciones y la envía a TRAZA.</div>
    </form>` : ''}`;

  $('#bCargarUno')?.addEventListener('click', async ev => {
    ev.target.disabled = true;
    const uno = async (reemplazar = false) => { try { const r = await api('/api/presion/cargar', { json: { ids: [t.id], reemplazar } }); toast(r.simulado ? 'Práctica: tarea armada (no se escribió en el 754).' : reemplazar ? 'Tarea reemplazada en el 754.' : 'Tarea cargada en el 754.'); navegar(); }
    catch (e) { if (e.status === 409 && e.datos?.ya_existe) dialogoReemplazar(e.message, () => uno(true)); else toast(e.status === 409 && e.datos?.hay_resultados ? 'El 754 tiene resultados: cárguelo desde el banco para ver cuáles.' : e.message, true); ev.target.disabled = false; } };
    await uno();
  });
  $('#bAnular')?.addEventListener('click', () => dialogo('Anular el trabajo', '<label>Motivo</label><input type="text" name="motivo" maxlength="500" required>',
    { ok: 'Anular', alAceptar: async fd => { await api(`/api/presion/trabajos/${t.id}/anular`, { json: { motivo: fd.get('motivo') } }); navegar(); } }));
  $('#bCerrar')?.addEventListener('click', async () => {
    if (!confirm('¿Terminar el trabajo? Ya no admitirá más pruebas (por ejemplo, el as-left).')) return;
    try { await api(`/api/presion/trabajos/${t.id}/cerrar`, { method: 'POST' }); toast('Trabajo terminado.'); irA('#/banco'); } catch (e) { toast(e.message, true); }
  });
  const f = $('#fRes'); if (!f) return;

  const leerFilas = () => base.map((b, i) => ({ n: b.n, sentido: b.sentido, nominal_pct: b.nominal_pct, presion: num(f[`p${i}`].value), salida: num(f[`s${i}`].value) }));
  const recalcular = () => {
    if (t.tipo === 'transmisor') {
      const r = calcPuntos(t, leerFilas());
      r.filas.forEach((x, i) => {
        const tr = f.querySelector(`tr[data-i="${i}"]`);
        tr.querySelector('[data-c=esp]').textContent = fNum(x.esp, 4);
        tr.querySelector('[data-c=err]').textContent = fSig(x.err, 3);
        tr.querySelector('[data-c=ok]').innerHTML = x.cumple == null ? '' : x.cumple ? '<span class="ok-txt">✓</span>' : '<span class="mal-txt">✗</span>';
      });
      $('#resumenCalc').innerHTML = `Cálculo local: ${chipRes(r.resultado)} · error máximo ${fSig(r.errMax, 3)} % · histéresis ${r.hist == null ? '—' : fNum(r.hist, 3) + ' %'} (el oficial lo hace Gestor CP al recibirla)`;
    } else {
      const d = num(f.disparo.value), rp = num(f.reposicion.value);
      if (d == null || isNaN(d)) { $('#resumenCalc').textContent = ''; return; }
      const err = d - pp.punto_disparo, banda = rp == null || isNaN(rp) ? null : Math.abs(d - rp);
      const okD = pp.tolerancia == null ? null : Math.abs(err) <= pp.tolerancia + 1e-9;
      const okB = banda == null || (pp.banda_min == null && pp.banda_max == null) ? null : (pp.banda_min == null || banda >= pp.banda_min - 1e-9) && (pp.banda_max == null || banda <= pp.banda_max + 1e-9);
      $('#resumenCalc').innerHTML = `Error del disparo ${fSig(err, 3)} bar ${okD == null ? '' : okD ? '<span class="ok-txt">✓</span>' : '<span class="mal-txt">✗</span>'} · banda muerta ${fNum(banda, 3)} bar ${okB == null ? '' : okB ? '<span class="ok-txt">✓</span>' : '<span class="mal-txt">✗</span>'}`;
    }
  };
  // Resultado del 754 elegido: un presostato trae disparo y reposición; un transmisor, sus puntos (presión del módulo y corriente medida).
  const pintarFilas = () => { f.querySelector('table.puntos tbody').innerHTML = base.map(filaHtml).join(''); };
  const aplicarResultado = () => {
    const r = resultados.find(x => String(x.indice) === f.r754.value);
    if (t.tipo === 'presostato' && r?.presostato) { f.disparo.value = r.presostato.disparo ?? ''; f.reposicion.value = r.presostato.reposicion ?? ''; }
    if (t.tipo === 'transmisor') {
      const pts = r?.puntos, span = s.rango_max - s.rango_min;
      if (pts?.length) {
        // Si el 754 guardó los mismos puntos del trabajo se llenan esas filas; si no, la tabla pasa a los puntos que guardó el 754.
        const calza = pts.length === base0.length && pts.every((p, i) => p.nominal == null || Math.abs(p.nominal - base0[i].nominal) <= Math.abs(span) * 0.005);
        if (calza) base = base0;
        else {
          let pv = null, se = 'sube';
          base = pts.map((p, i) => { const nom = p.nominal ?? p.presion; if (pv != null) se = nom > pv + 1e-9 ? 'sube' : nom < pv - 1e-9 ? 'baja' : se; pv = nom;
            return { n: i + 1, sentido: se, nominal_pct: 100 * (nom - s.rango_min) / span, nominal: nom }; });
        }
        pintarFilas();
        pts.forEach((p, i) => { f[`p${i}`].value = p.presion; f[`s${i}`].value = p.salida; });
        $('#avisoCaptura').innerHTML = `Resultado <b>${esc(r.nombre)}</b> (${esc(r.fecha)}): se llenaron los ${pts.length} puntos que guardó el 754 (presión del módulo y corriente medida).`
          + (calza ? '' : ` El 754 guardó puntos distintos a los del trabajo (${pts.map(p => fNum(p.nominal ?? p.presion, 2)).join(' · ')} bar): la tabla muestra los del 754.`)
          + ' Revíselos y guarde la prueba; el resultado completo del 754 viaja con ella.';
      } else {
        if (base !== base0) { base = base0; pintarFilas(); }
        $('#avisoCaptura').innerHTML = r ? `Resultado <b>${esc(r.nombre)}</b> (${esc(r.fecha)}): no trae puntos de transmisor. Escriba los valores que muestra el 754; el resultado completo del 754 viaja con la prueba.`
          : 'Escriba, para cada punto, la presión que midió el módulo del 754 y la corriente que leyó (mA), tal como las muestra el 754 en el resultado.';
      }
    }
    recalcular();
  };
  f.r754.onchange = aplicarResultado;
  f.oninput = recalcular;
  $('#bNominal')?.addEventListener('click', () => { base.forEach((b, i) => f[`p${i}`].value = +b.nominal.toFixed(4)); recalcular(); });
  $('#bSimular')?.addEventListener('click', () => {
    const rnd = (a) => (Math.random() * 2 - 1) * a;
    if (t.tipo === 'transmisor') {
      const span = s.rango_max - s.rango_min, off = rnd(0.04), gan = rnd(0.0015);
      base.forEach((b, i) => {
        const pr = b.nominal + rnd(span * 0.002); f[`p${i}`].value = pr.toFixed(4);
        f[`s${i}`].value = (4 + 16 * (pr - s.rango_min) / span * (1 + gan) + off + (b.sentido === 'baja' ? 0.006 : 0) + rnd(0.003)).toFixed(4);
      });
    } else { const d = pp.punto_disparo + rnd((pp.tolerancia || 0.2) * 0.8); f.disparo.value = d.toFixed(3); f.reposicion.value = (d - ((pp.banda_min ?? 0.5) + (pp.banda_max ?? 1)) / 2 * (pp.sube === false ? -1 : 1)).toFixed(3); }
    recalcular();
  });
  aplicarResultado();
  f.onsubmit = async ev => {
    ev.preventDefault(); $('#resErr').textContent = '';
    const cuerpo = { fase: f.fase.value, resultado754: f.r754.value === '' ? null : Number(f.r754.value) };
    if (t.tipo === 'transmisor') {
      const filas = leerFilas().filter(x => x.presion != null || x.salida != null);
      if (filas.some(x => isNaN(x.presion) || isNaN(x.salida) || x.presion == null || x.salida == null)) { $('#resErr').textContent = 'Cada punto usado necesita presión y corriente (números).'; return; }
      cuerpo.puntos = filas;
      if (filas.length < base.length && !confirm(`Registró ${filas.length} de ${base.length} puntos. ¿Guardar así?`)) return;
    } else cuerpo.presostato = { disparo: num(f.disparo.value), reposicion: num(f.reposicion.value) };
    try { const e = await api(`/api/presion/trabajos/${t.id}/prueba`, { json: cuerpo }); toast('Prueba guardada en esta PC. Revísela y envíela.'); irA(`#/prueba/${e.id}`); }
    catch (e) { $('#resErr').textContent = e.message; }
  };
}

/* ================= Mis pruebas ================= */
// 09-12-2026: «Mis pruebas» se ordena por ronda, como «Mis rondas en curso» del Inicio: arriba las rondas en curso, después las que ya pasaron,
// y aparte lo que no es de una ronda (fuera de ronda, pruebas libres y práctica). Cada ronda se abre con una pestaña por banco: sus tags
// (para preparar) y las pruebas de esta PC en esa ronda. La lista completa con filtros quedó en #/pruebas/lista.
const esFuera = e => e.fueraRonda || e.simulada || e.libre || (!e.ronda && e.rondaId == null);
const filaPrueba = (e, rv, repetir) => {
  const sv = rv?.[e.id], corregida = sv?.rev > 0;
  return `<tr class="clic${repetir ? ' fila-rechazada' : ''}" onclick="irA('#/prueba/${e.id}')"><td>${fFecha(e.inicio)}</td><td>${e.banco === 'presion' ? 'Presión' : e.banco === 'temperatura' ? 'Temperatura' : esc(e.banco)}</td>
    <td><b>${esc(corregida && sv.tid !== e.tid ? sv.tag_nombre || 'Prueba libre' : e.tag || (e.libre ? e.numeroLibre || 'Prueba libre' : '—'))}</b>${e.numeroLibre ? `<div class="sub">Libre ${esc(e.numeroLibre)} · ${esc(e.descripcionLibre || '')}</div>` : ''}<div class="sub">${esc(corregida && sv.sensor_modelo ? `${sv.sensor_modelo} · ${sv.sensor_serie || ''}` : e.sensor)}</div></td>
    <td>${esc(FASE[e.fase] || e.fase)}<div class="sub">${e.simulada ? chip('sim', 'Práctica') : e.fueraRonda ? 'Fuera de ronda' : esc(e.ronda || '—')}</div></td><td>${chipRes(corregida ? sv.resultado : e.resultado)}${corregida && sv.clase_objetivo ? `<div class="sub">clase ${esc(sv.clase_objetivo)}</div>` : ''}</td>
    <td>${chipReg(e)}${e.error ? `<div class="sub mal-txt">${esc(e.error)}</div>` : ''}</td>
    <td>${rv ? celdaRevision(e, sv, repetir) : e.estado === 'recibida' ? '<span class="sub">consultando…</span>' : '<span class="sub">—</span>'}
      ${puedeCorregir(e, sv) ? `<div><a href="${rutaCorregir(e)}" onclick="event.stopPropagation()" title="Tag equivocado, datos del sensor, ficha u observaciones">Corregir…</a></div>` : ''}</td></tr>`;
};
// Tabla de pruebas con la «Revisión en TRAZA», que se consulta después de pintar. reg = todo el registro (para saber si una rechazada ya se repitió).
async function panelPruebas(cont, lista, titulo, reg, rv = null) {
  lista = [...lista].sort((a, b) => new Date(b.inicio) - new Date(a.inicio));
  cont.innerHTML = `<div class="panel tabla">${titulo ? `<div class="cab-tabla"><h2>${esc(titulo)}</h2><span class="sub">${lista.length} prueba(s)</span></div>` : ''}
    <table><thead><tr><th>Fecha</th><th>Banco</th><th>Tag</th><th>Fase y ronda</th><th>Resultado</th><th>Envío</th><th>Revisión en TRAZA</th></tr></thead><tbody></tbody></table></div>`;
  const tb = cont.querySelector('tbody');
  const pintar = () => { const rep = rv ? porRepetir(reg, rv) : []; tb.innerHTML = lista.length ? lista.map(e => filaPrueba(e, rv, rep.includes(e))).join('') : `<tr><td colspan="7" class="vacio">${titulo ? 'Todavía no hay pruebas.' : 'No hay pruebas con ese filtro.'}</td></tr>`; };
  pintar();
  if (!rv && lista.some(e => e.estado === 'recibida')) { rv = await revisionServidor(lista); if (tb.isConnected) pintar(); }
}
async function vPruebas(v) {
  const [reg, rcp, rct] = await Promise.all([api('/api/registro'), api('/api/cp/rondas?cerradas=true').catch(() => []), api('/api/ct/rondas?cerradas=true').catch(() => [])]);
  const cpId = new Map(rcp.map(r => [r.id, r])), ctId = new Map(rct.map(r => [r.id, r]));
  // El calendario es uno solo: la misma ronda (mismo id) en Gestor CP y en Gestor CT.
  const vistas = [...new Map([...rct, ...rcp].map(r => [r.id, r])).values()].map(r => ({ r, mias: reg.filter(e => deRonda(e, r)) })).filter(x => esMia(x.r) || x.mias.length);
  const curso = vistas.filter(x => enCurso(x.r)).sort((a, b) => a.r.fin.localeCompare(b.r.fin));
  const pasadas = vistas.filter(x => x.r.estado === 'cerrada').sort((a, b) => b.r.inicio.localeCompare(a.r.inicio));
  const fuera = reg.filter(esFuera);
  const nSin = l => l.filter(e => ['sin_enviar', 'pendiente', 'rechazada'].includes(e.estado)).length;
  const resumen = l => { const p = l.filter(e => e.banco === 'presion').length, s = nSin(l);
    return `<div class="sub">Mis pruebas: <b>${l.length}</b>${l.length ? ` (presión ${p} · temperatura ${l.length - p})` : ''}${s ? ` · <span class="mal-txt">${s} sin enviar</span>` : ''}</div>`; };
  const tarjeta = ({ r, mias }) => `<div class="tarjeta" onclick="irA(rutaRonda(${r.id}))">
      <div class="t-cab"><h3>${esc(rondaTxt(r))}</h3>${chipRonda(r)}</div>
      <div class="sub">${fDia(r.inicio)} al ${fDia(r.fin)}${r.tipo === 'puntual' ? ' · puntual' : ''}</div>${resumen(mias)}
      <div class="t-pie">${kpisRonda(r.id, cpId.get(r.id), ctId.get(r.id), r)}</div></div>`;
  const sinEnviar = reg.filter(e => e.estado === 'sin_enviar'), pend = reg.filter(e => e.estado === 'pendiente'), rech = reg.filter(e => e.estado === 'rechazada');
  v.innerHTML = `
    ${sinEnviar.length || pend.length || rech.length ? `<div class="aviso">${[
      sinEnviar.length ? `<a href="#/pruebas/lista?estado=sin_enviar">${sinEnviar.length} sin enviar</a>` : '', pend.length ? `<a href="#/pruebas/lista?estado=pendiente">${pend.length} pendiente(s) de llegar a TRAZA</a>` : '',
      rech.length ? `<a href="#/pruebas/lista?estado=rechazada">${rech.length} rechazada(s) por la PC</a>` : ''].filter(Boolean).join(' · ')}</div>` : ''}
    <div id="avisoRevIngMP"></div>
    <div class="panel"><div class="cabecera"><h2>Mis pruebas (en esta PC)</h2><div class="fila"><button onclick="pruebaLibre()" title="Verificar en el pozo un sensor que no está instalado en un tag (repuesto o sensor nuevo)">Prueba libre (sensor sin tag)…</button><a class="boton" href="#/pruebas/lista">Todas en una lista…</a></div></div>
      <div class="sub">Por ronda, como en el Inicio. Clic en una ronda para ver sus tags (y preparar) y sus pruebas, con una pestaña por banco.</div></div>
    <div id="panelLibres"></div>
    <div class="panel"><h2>Rondas en curso</h2>${curso.length ? `<div class="rejilla ancha">${curso.map(tarjeta).join('')}</div>` : '<div class="vacio">No tiene rondas en curso.</div>'}</div>
    <div class="panel"><h2>Rondas pasadas</h2>${pasadas.length ? `<div class="rejilla ancha">${pasadas.map(tarjeta).join('')}</div>` : '<div class="vacio">Todavía no hay rondas pasadas con pruebas suyas.</div>'}</div>
    <div class="panel"><h2>Fuera de ronda, libres y práctica</h2><div class="rejilla ancha"><div class="tarjeta" onclick="irA('#/pruebas/lista?grupo=fuera&estado=todas')">
      <div class="t-cab"><h3>Pruebas que no son de una ronda</h3></div>
      <div class="sub">Fuera de ronda ${fuera.filter(e => e.fueraRonda).length} · libres ${fuera.filter(e => e.libre).length} · práctica ${fuera.filter(e => e.simulada).length}</div>${resumen(fuera)}</div></div></div>`;
  panelLibres($('#panelLibres'));   // libres.js (fase 3): las pruebas libres sin asociar de esta PC
  if (reg.some(e => e.estado === 'recibida')) {
    const rep = porRepetir(reg, await revisionServidor(reg)), box = $('#avisoRevIngMP');
    if (rep.length && box?.isConnected) box.innerHTML = `<div class="aviso mal"><b>${rep.length} prueba(s) rechazada(s) por el ingeniero: hay que repetirlas.</b>
      ${rep.slice(0, 5).map(e => esc(e.tag || 'prueba libre')).join(', ')}${rep.length > 5 ? '…' : ''}. <a href="#/pruebas/lista?estado=rechazada_ing">Ver la lista</a></div>`;
  }
}
// La lista completa (antes era «Mis pruebas»): filtros por estado y banco; grupo=fuera deja solo lo que no es de una ronda.
async function vPruebasLista(v) {
  const reg = await api('/api/registro');
  // 28-12-2026: 4 filtros (antes 8). Los enlaces viejos (?estado=sin_enviar, pendiente, rechazada, rechazada_ing) caen en «Por atender»; activas = Todas.
  const VIEJOS = { activas: 'todas', sin_enviar: 'atender', pendiente: 'atender', rechazada: 'atender', rechazada_ing: 'atender' };
  const q = params(), estado = VIEJOS[q.get('estado')] || q.get('estado') || 'todas', banco = q.get('banco') || '', grupo = q.get('grupo') || '';
  // «Por atender» incluye las rechazadas por el ingeniero que hay que repetir: se consulta a TRAZA antes de contar (sin conexión, no se cuentan).
  const rv = await revisionServidor(reg), repetir = new Set(porRepetir(reg, rv).map(e => e.id));
  const ATENDER = ['sin_asociar', 'sin_enviar', 'pendiente', 'rechazada'];
  const filtros = {
    atender: ['Por atender', e => ATENDER.includes(e.estado) || repetir.has(e.id), 'Sin asociar, sin enviar, pendientes de llegar a TRAZA, rechazadas al recibirlas o rechazadas por el ingeniero (hay que repetirlas)'],
    recibida: ['Enviadas', e => e.estado === 'recibida', 'Recibidas por TRAZA'],
    descartada: ['Descartadas', e => e.estado === 'descartada', 'Las que se descartaron con motivo'],
    todas: ['Todas', e => e.estado !== 'descartada', 'Todas menos las descartadas'] };
  const delBanco = reg.filter(e => (!banco || e.banco === banco) && (grupo !== 'fuera' || esFuera(e)));
  const lista = delBanco.filter(filtros[estado]?.[1] || filtros.todas[1]);
  const url = (est, ban) => `#/pruebas/lista?estado=${est}${ban ? '&banco=' + ban : ''}${grupo ? '&grupo=' + grupo : ''}`;
  v.innerHTML = `<div class="panel"><div class="cabecera"><h2>${grupo === 'fuera' ? 'Mis pruebas · fuera de ronda, libres y práctica' : 'Mis pruebas · lista completa'}</h2>
      <div class="fila">${volver('#/pruebas', 'Mis pruebas')}</div></div>
      <div class="fila">${Object.entries(filtros).map(([k, [n, f, t]]) => { const c = delBanco.filter(f).length;
        return `<a class="boton ${k === estado ? 'primario' : ''}" href="${url(k, banco)}" title="${esc(t)}">${n} (${c})</a>`; }).join('')}
        <select id="mpBanco" style="margin-left:auto;width:auto" title="Banco">${[['', 'Los dos bancos'], ['presion', 'Presión'], ['temperatura', 'Temperatura']].map(([k, n]) => `<option value="${k}" ${k === banco ? 'selected' : ''}>${n}</option>`).join('')}</select></div>
      <div class="sub" style="margin-top:6px">Las pendientes se reintentan solas. Las enviadas se pueden <b>corregir</b> sin medir de nuevo.</div></div>
    <div id="listaMP"></div>`;
  $('#mpBanco').onchange = ev => irA(url(estado, ev.target.value));
  await panelPruebas($('#listaMP'), lista, '', reg, rv);
}

/* ================= Prueba: revisar, enviar, descartar, etiqueta ================= */
async function vPrueba(v, id) {
  const d = await api(`/api/registro/${id}`), e = d.entrada, p = d.prueba || {};
  if (e.banco === 'temperatura') return vPruebaTemp(v, d);   // temperatura.js
  let t = null; try { if (e.trabajoId) t = await api(`/api/presion/trabajos/${e.trabajoId}`); } catch { }
  const cfg = p.config || {};
  let tabla = '';
  if (e.tipo === 'transmisor' && t) {
    const r = calcPuntos(t, p.puntos || []);
    tabla = `<table><thead><tr><th>N.º</th><th>Sentido</th><th class="num">% rango</th><th class="num">Presión (bar)</th><th class="num">Medida (mA)</th><th class="num">Esperada (mA)</th><th class="num">Error (% alcance)</th><th></th></tr></thead><tbody>
      ${r.filas.map(x => `<tr><td>${x.n}</td><td>${esc(x.sentido || '')}</td><td class="num">${fNum(x.nominal_pct, 1)}</td><td class="num">${fNum(x.presion, 4)}</td><td class="num">${fNum(x.salida, 4)}</td>
        <td class="num">${fNum(x.esp, 4)}</td><td class="num">${fSig(x.err, 3)}</td><td>${x.cumple == null ? '' : x.cumple ? '<span class="ok-txt">✓</span>' : '<span class="mal-txt">✗</span>'}</td></tr>`).join('')}</tbody></table>
      <div class="sub" style="margin-top:6px">Histéresis ${r.hist == null ? '—' : fNum(r.hist, 3) + ' %'} · error máximo ${fSig(r.errMax, 3)} % · tolerancia ± ${cfg.tolerancia_pct ?? '—'} %</div>`;
  } else if (p.presostato) tabla = `<dl class="datos"><dt>Disparo</dt><dd>${fNum(p.presostato.disparo)} bar</dd><dt>Reposición</dt><dd>${fNum(p.presostato.reposicion)} bar</dd>
      <dt>Punto de disparo</dt><dd>${cfg.presostato?.punto_disparo ?? '—'} bar ± ${cfg.presostato?.tolerancia ?? '—'}</dd></dl>`;
  const puedeEnviar = e.estado === 'sin_enviar', puedeReintentar = e.estado === 'pendiente' || e.estado === 'rechazada';
  v.innerHTML = `<div class="panel"><div class="cabecera"><div><h2>${esc(e.tag || e.numeroLibre || 'Prueba')} · ${esc(FASE[e.fase] || e.fase)} ${chipRes(e.resultado)} ${e.simulada ? chip('sim', 'Práctica') : ''}</h2>
      <div class="sub">${e.tid ? `${esc(e.tid)} · ${esc(e.central || '')} · ${esc(e.descripcion || '')}` : e.numeroLibre ? 'Prueba libre (sensor sin tag)' : ''}</div></div>
      <div class="fila">${t && PAG_PREVIA !== `#/trabajo/${t.id}` ? `<a class="boton" href="#/trabajo/${t.id}">Trabajo</a>` : ''}${volverAnterior('#/pruebas', 'Mis pruebas')}</div></div>
    <div class="aviso ${e.estado === 'recibida' ? 'ok' : e.estado === 'rechazada' ? 'mal' : ''}"><b>${esc(EST_REG[e.estado] || e.estado)}</b>
      ${e.estado === 'recibida' ? ` · TRAZA la recibió el ${fFecha(e.recibida)} con la misma huella (${esc(e.hash.slice(0, 16))}…). Estado en TRAZA: ${esc(e.estadoServidor || '')}${e.resultadoServidor ? ' · resultado oficial: ' + esc(e.resultadoServidor) : ''}.` : ''}
      ${e.estado === 'sin_enviar' ? ' · Revísela, escriba sus observaciones y envíela, o descártela.' : ''}
      ${e.error ? `<div>${esc(e.error)}</div>` : ''}${e.estado === 'descartada' ? ` · ${esc(e.motivoDescarte)}<div class="sub">${e.descarteAvisado ? (e.errorAviso ? esc(e.errorAviso) : 'TRAZA tiene el aviso del descarte.') : 'Aviso a TRAZA pendiente' + (e.errorAviso ? ': ' + esc(e.errorAviso) : ' (se envía solo).')}</div>` : ''}</div>
    ${e.estado === 'recibida' ? '<div id="revP" style="margin:8px 0"></div>' : ''}${cajaLibre(e)}
    <dl class="datos">
      <dt>Sensor</dt><dd>${esc(e.sensor)} · ${esc(TIPO[e.tipo] || e.tipo)}</dd>
      <dt>Fecha</dt><dd>${fFecha(e.inicio)} · ${e.captura === '754' ? `leída del 754 (${esc(p.equipo?.modelo || '')} S/N ${esc(p.equipo?.serie || '')})` : 'captura manual'}</dd>
      <dt>Ronda</dt><dd>${e.simulada ? 'Práctica' : e.estado === 'sin_asociar' ? 'Prueba libre: se decide al asociarla a un tag' : e.fueraRonda ? `Fuera de ronda: ${esc(e.motivoFueraRonda)}` : esc(e.ronda || '—')}</dd>
      <dt>Técnico</dt><dd>${esc(e.tecnicoNombre || '')}</dd>
      <dt>Ficha</dt><dd>${esc(p.ficha?.observaciones || '')}${t ? `<div class="fotos" style="margin-top:6px">${t.fotos.map(f => `<a href="/api/presion/trabajos/${t.id}/fotos/${f.n}" target="_blank"><img src="/api/presion/trabajos/${t.id}/fotos/${f.n}" alt=""></a>`).join('')}</div>` : ''}</dd>
      <dt>Archivo</dt><dd><code>${esc(e.archivo)}.json</code> · <a href="/api/registro/${e.id}/json">JSON</a> · <a href="/api/registro/${e.id}/excel">Excel</a></dd>
      <dt>Huella SHA-256</dt><dd><code>${esc(e.hash)}</code></dd>
      ${e.observaciones ? `<dt>Observaciones</dt><dd>${esc(e.observaciones)}</dd>` : ''}
    </dl></div>
    <div class="panel"><h3>Resultado</h3>${tabla || '<div class="vacio">Sin datos.</div>'}</div>
    <div class="panel"><div class="cabecera"><h3 style="margin:0">Informe de la prueba</h3><button id="bImpP">🖨 Imprimir informe</button></div>
      <div class="sub" style="margin:4px 0 8px">El mismo informe de TRAZA (Gestor CP), armado aquí con los datos de la prueba. Para guardarlo en PDF elija «Guardar como PDF» al imprimir.${e.estado === 'recibida' ? ' El oficial, con la revisión del ingeniero, es «📄 Informe (PDF)».' : ''}</div>
      <div class="informe-ct" id="infP"><div class="vacio">Armando el informe…</div></div></div>
    <div class="panel">
      ${puedeEnviar ? `<label>Observaciones (opcional; viajan selladas con la prueba)</label><textarea id="obsEnvio" maxlength="2000"></textarea>` : ''}
      <div class="acciones">
        ${e.estado === 'recibida' ? `<a class="boton" href="/api/cp/pruebas/${encodeURIComponent(e.id)}/informe.pdf" target="_blank" rel="noopener" title="Informe en PDF generado por TRAZA (Gestor CP)">📄 Informe (PDF)</a>` : ''}
        ${e.estado !== 'descartada' ? '<button id="bEtiqueta">🏷 Imprimir etiqueta</button>' : ''}
        ${puedeEnviar || puedeReintentar ? '<button class="peligro" id="bDescartar">Descartar…</button>' : ''}
        ${puedeReintentar ? '<button class="primario" id="bReintentar">Reintentar el envío</button>' : ''}
        ${puedeEnviar ? '<button class="primario" id="bEnviar">Enviar a TRAZA</button>' : ''}
      </div></div>`;
  $('#bEnviar')?.addEventListener('click', async ev => {
    ev.target.disabled = true;
    try { const r = await api(`/api/registro/${id}/enviar`, { json: { observaciones: $('#obsEnvio').value } }); toast(r.estado === 'recibida' ? '✔ Enviada con éxito: TRAZA confirmó la huella.' : (EST_REG[r.estado] || r.estado) + (r.error ? ': ' + r.error : ''), r.estado !== 'recibida'); navegar(); }
    catch (e) { toast(e.message, true); ev.target.disabled = false; }
  });
  $('#bReintentar')?.addEventListener('click', async ev => {
    ev.target.disabled = true;
    try { const r = await api(`/api/registro/${id}/reintentar`, { method: 'POST' }); toast(r.estado === 'recibida' ? '✔ Enviada con éxito.' : r.error || r.estado, r.estado !== 'recibida'); navegar(); }
    catch (e) { toast(e.message, true); ev.target.disabled = false; }
  });
  // 28-12-2026: lo que decidió el ingeniero y, si se puede, «Corregir…» (como en temperatura).
  if (e.estado === 'recibida') revisionServidor([e]).then(rv => {
    const box = $('#revP'); if (!box?.isConnected) return;
    const sv = rv[e.id];
    box.innerHTML = celdaRevision(e, sv, sv?.estado === 'rechazada') + (sv?.correccion_pendiente > 0 ? ' <span class="sub">· corrección esperando al ingeniero</span>' : '')
      + (puedeCorregir(e, sv) ? ` <a class="boton chico" href="${rutaCorregir(e)}" title="Tag equivocado, datos del sensor, ficha u observaciones">Corregir…</a>` : '');
  });
  $('#bDescartar')?.addEventListener('click', () => dialogo('Descartar la prueba', `<div class="sub">La prueba no se envía. Queda en esta PC marcada como descartada, por trazabilidad.</div>
      <div class="fila" style="margin:8px 0">${['Práctica', 'Sensor mal conectado', 'Falla del 754 o del módulo', 'Se repetirá'].map(m => `<button type="button" class="chico" onclick="this.form.motivo.value='${m}'">${m}</button>`).join('')}</div>
      <label>Motivo</label><input type="text" name="motivo" maxlength="500" required>`,
    { ok: 'Descartar', alAceptar: async fd => { await api(`/api/registro/${id}/descartar`, { json: { motivo: fd.get('motivo') } }); navegar(); } }));
  $('#bEtiqueta')?.addEventListener('click', () => etiqueta(id));
  // Informe (10-12-2026): GestorCPInforme (comun/informe_cp.js, el de TRAZA) con los datos sellados de la prueba.
  let dInf = null, exInf = null;
  try {
    const [pq] = await Promise.all([api(`/api/registro/${e.id}/json`), cargarInformeCp()]);
    dInf = datosInformeCp(e, pq);
    const fotos = Object.fromEntries((pq.ficha?.fotos || []).filter(x => x.datos).map(x => [x.n, `data:${x.mime || 'image/jpeg'};base64,${x.datos}`]));
    exInf = { logo: '/comun/logo-coopelesca-electricidad.png', foto: n => fotos[n] || '', emitido: new Date().toISOString() };
    $('#infP').innerHTML = GestorCPInforme.prueba(dInf, exInf);
  } catch (er) { $('#infP').innerHTML = `<div class="aviso mal">No se pudo armar el informe: ${esc(er.message)}</div>`; }
  $('#bImpP').onclick = () => dInf ? GestorCPInforme.imprimir(dInf, exInf) : toast('El informe no está listo.', true);
}
function cargarInformeCp() {
  if (window.GestorCPInforme) return Promise.resolve();
  return new Promise((ok, mal) => { const s = document.createElement('script'); s.src = '/comun/informe_cp.js?v=1'; s.onload = ok; s.onerror = () => mal(new Error('No se pudo cargar el informe (comun/informe_cp.js).')); document.head.appendChild(s); });
}
/* Lo que GestorCPInforme.prueba espera (lo mismo que GET /cp/api/pruebas/{id} de TRAZA), armado con el JSON sellado de la Estación.
   Los cálculos son los mismos de Gestor CP: salida esperada, error en % del alcance y en bar, histéresis. */
function datosInformeCp(e, pq) {
  const cfg = pq.config || {}, cp = cfg.configuracion_cp || {}, s = cp.sensor || {};
  const mn = s.rango_min ?? cfg.rango_min, mx = s.rango_max ?? cfg.rango_max, tol = cfg.tolerancia_pct ?? cp.tolerancia_pct;
  let puntos = [], hist = null, presostato = null;
  if (e.tipo === 'transmisor') {
    const r = calcPuntos({ config: { ...cp, sensor: { ...s, rango_min: mn, rango_max: mx }, tolerancia_pct: tol } }, pq.puntos || []);
    hist = r.hist;
    puntos = r.filas.map(x => ({ n: x.n, sentido: x.sentido, nominal_pct: x.nominal_pct, presion: x.presion, salida: x.salida, salida_esperada: x.esp, error_pct: x.err,
      error_unid: x.err == null ? null : x.err / 100 * (mx - mn), tolerancia_pct: tol, cumple: x.cumple }));
  } else if (pq.presostato) {
    const c = cfg.presostato || cp.presostato || {}, dis = pq.presostato.disparo, rep = pq.presostato.reposicion;
    const banda = dis == null || rep == null ? null : Math.abs(dis - rep);
    presostato = { ...c, disparo: dis, reposicion: rep, error_disparo: dis == null || c.punto_disparo == null ? null : dis - c.punto_disparo, banda_muerta: banda,
      sube: c.sube === false ? 0 : 1, normal_cerrado: c.normal_cerrado ? 1 : 0,
      cumple_disparo: dis == null || c.tolerancia == null ? null : Math.abs(dis - c.punto_disparo) <= c.tolerancia + 1e-9,
      cumple_banda: banda == null || (c.banda_min == null && c.banda_max == null) ? null : (c.banda_min == null || banda >= c.banda_min - 1e-9) && (c.banda_max == null || banda <= c.banda_max + 1e-9) };
  }
  return {
    prueba: { id: e.id, tipo: e.tipo, fase: e.fase, resultado: e.resultado, inicio: pq.inicio || e.inicio, fin: pq.fin || e.fin, tag_nombre: e.tag || (e.numeroLibre ? 'Prueba libre ' + e.numeroLibre : null), tid: e.tid, central: e.central,
      ronda_id: e.rondaId, ronda_nombre: e.ronda, fuera_ronda: e.fueraRonda, motivo_fuera_ronda: e.motivoFueraRonda, tecnico_nombre: e.tecnicoNombre, simulada: e.simulada,
      estacion: pq.estacion, version_estacion: pq.version_estacion, hash: e.hash, n_puntos: e.nPuntos, histeresis_max_pct: hist, estado: e.simulada ? 'simulada' : 'borrador' },
    sensor: { ...s, rango_min: mn, rango_max: mx }, config: { ...cfg, tolerancia_pct: tol, captura: cfg.captura === '754' ? 'automatica' : 'manual' },
    equipo: pq.equipo, patrones: pq.equipo?.patrones || [], ficha: pq.ficha, notas: e.observaciones, fotos: (pq.ficha?.fotos || []).map(x => ({ n: x.n })), puntos, presostato,
  };
}
async function etiqueta(id) {
  let est, def;
  try { [est, def] = await Promise.all([api('/api/etiqueta/estado'), api(`/api/registro/${id}/etiqueta`)]); } catch (e) { toast(e.message, true); return; }
  dialogo('Etiqueta del sensor', `${est.lista && est.conectada === false ? `<div class="aviso">${esc(est.mensaje)} Si imprime, la etiqueta queda en la cola y sale al conectarla.</div>` : ''}${est.lista ? `<div class="sub">Impresora ${esc(est.impresora)} · ${esc(est.papel || '')}</div>` : `<div class="aviso mal">Impresora no disponible: ${esc(est.mensaje || est.impresora)}</div>`}
    <label>Línea 1</label><input type="text" name="l1" maxlength="60" value="${esc(def.linea1)}">
    <label>Línea 2</label><input type="text" name="l2" maxlength="40" value="${esc(def.linea2)}">
    <label>Línea 3</label><input type="text" name="l3" maxlength="40" value="${esc(def.linea3)}">
    <div class="fila" style="margin-top:6px"><label style="color:inherit"><input type="checkbox" name="marco" ${def.marco ? 'checked' : ''}> Marco</label><label>Copias</label><input type="number" name="copias" min="1" max="5" value="1" style="width:70px"></div>
    <div class="etiqueta-vista"><img id="vistaEt" alt="Vista previa"></div><div class="sub" id="letraEt"></div>`,
    { ok: est.lista ? 'Imprimir' : null, alAbrir: f => {
        const vista = async () => {
          const u = `/api/etiqueta/vista.png?l1=${encodeURIComponent(f.l1.value)}&l2=${encodeURIComponent(f.l2.value)}&l3=${encodeURIComponent(f.l3.value)}&marco=${f.marco.checked}`;
          try { const r = await fetch(u); if (r.ok) { $('#vistaEt').src = URL.createObjectURL(await r.blob()); $('#letraEt').textContent = r.headers.get('X-Letra-Legible') === '0' ? 'Aviso: el texto queda con letra muy pequeña.' : ''; } } catch { }
        };
        f.oninput = () => { clearTimeout(f.h); f.h = setTimeout(vista, 250); }; vista();
      },
      alAceptar: async fd => { await api('/api/etiqueta/imprimir', { json: { linea1: fd.get('l1'), linea2: fd.get('l2'), linea3: fd.get('l3'), marco: !!fd.get('marco'), copias: Number(fd.get('copias')) } }); toast('Etiqueta enviada a la impresora.'); } });
}

/* ================= Equipos ================= */
async function vEquipos(v) {
  const [ag, et, pats, resp, coms] = await Promise.all([api('/api/754/estado'), api('/api/etiqueta/estado').catch(e => ({ lista: false, mensaje: e.message })), api('/api/cp/patrones').catch(() => []), api('/api/754/respaldos').catch(() => []), api('/api/puertos').catch(() => null)]);
  const e = ag.estado, cable = !coms || !e?.puerto || coms.includes(e.puerto);
  // 09-12-2026: «Listo» decía solo que el agente responde. Ahora se separa el agente (en marcha) del equipo (cable conectado o no).
  v.innerHTML = `<div class="panel"><div class="cabecera"><h2>Fluke 754 (agente)</h2><div class="fila"><button id="bBorrar754" ${ag.conectado && cable && YO?.tecnico ? '' : 'disabled'}>Borrar pruebas del 754…</button><button id="bIdent" ${ag.conectado && cable ? '' : 'disabled'}>Identificar el 754</button></div></div>
      ${ag.conectado ? `<dl class="datos"><dt>Agente</dt><dd>${esc(ag.url)} · ${e.ocupado ? chip('aviso', 'Ocupado: ' + e.operacion) : chip('info', 'En marcha')}</dd>
        <dt>Puerto</dt><dd>${esc(e.puerto || '')} · ${cable ? chip('ok', 'Cable conectado') : chip('mal', 'Desconectado')}${cable ? '' : `<div class="sub">${e.puerto === 'auto' ? 'No se detectó el cable del 754' : esc(e.puerto) + ' no existe en esta PC'}: conecte el cable USB del 754.</div>`}</dd><dt>Librería</dt><dd>${e.dllExiste ? esc(e.dll) : '<span class="mal-txt">No se encontró dpclnk3.dll</span>'}</dd>
        <dt>Instrumento</dt><dd id="instr">${e.instrumento ? `${esc(e.instrumento.modelo)} · S/N ${esc(e.instrumento.serie)} · firmware ${esc(e.instrumento.firmware)}<div class="sub">Última identificación; para confirmar que está encendido, «Identificar el 754».</div>` : 'Todavía no identificado'}</dd>
        <dt>Última operación</dt><dd>${fFecha(e.ultimaOperacion)}</dd>${e.ultimoError ? `<dt>Último error</dt><dd class="mal-txt">${esc(e.ultimoError)}</dd>` : ''}</dl>`
      : `<div class="aviso mal">${esc(ag.error)}</div>`}
      ${resp.length ? `<h3>Respaldos de la memoria del 754 (antes de cada carga)</h3><div class="sub">${resp.slice(0, 8).map(r => `<div><code>${esc(r.nombre)}</code></div>`).join('')}</div>` : ''}</div>
    <div class="panel"><h2>Patrones (Gestor CP)</h2>
      ${pats.length ? `<table><thead><tr><th>Patrón</th><th>Equipo</th><th>Serie</th><th>Rango</th><th>Certificado</th><th>Vence</th><th>Estado</th></tr></thead><tbody>${pats.filter(x => x.activo === 1).map(x => `<tr><td><b>${esc(x.descripcion || TIPO_PATRON[x.tipo] || x.tipo)}</b>${x.descripcion ? '<div class="sub">' + esc(TIPO_PATRON[x.tipo] || x.tipo) + '</div>' : ''}</td><td>${esc([x.marca, x.modelo].filter(Boolean).join(' '))}</td><td>${esc(x.serie)}</td><td>${rangoPatron(x)}</td><td>${esc(x.certificado || '')}</td><td>${fDia(x.vence)}</td>
        <td>${chip(x.estado === 'vigente' ? 'ok' : x.estado === 'por_vencer' ? 'aviso' : x.estado === 'vencido' ? 'mal' : 'info', x.estado)}</td></tr>`).join('')}</tbody></table>` : '<div class="vacio">Sin patrones registrados en Gestor CP.</div>'}</div>
    <div id="eqPozo"><div class="panel"><h2>Pozo Fluke 9143 (agente)</h2><div class="sub">Cargando…</div></div></div>
    <div class="panel"><div class="cabecera"><h2>Impresora de etiquetas</h2><button id="bEtqLibre">Etiqueta libre…</button></div>${et.lista && et.conectada === false ? `<div class="aviso">${esc(et.mensaje)} · ${esc(et.papel || '')}</div>` : et.lista ? `<div class="aviso ok">${esc(et.impresora)} conectada · ${esc(et.papel || '')} (${et.anchoMm} × ${et.altoMm} mm)</div>` : `<div class="aviso">${esc(et.impresora || 'M511')}: ${esc(et.mensaje || 'no disponible')}</div>`}</div>
    <div class="panel"><h2>TRAZA</h2><dl class="datos"><dt>Dirección</dt><dd>${esc(INFO.traza)}${INFO.desarrollo ? ' (desarrollo)' : ''}</dd><dt>Usuario</dt><dd>${esc(YO?.nombre || '')} (${esc(YO?.cuenta || '')}) · ${esc(YO?.rol || '')}</dd>
      <dt>Esta PC</dt><dd>${esc(INFO.equipo)} · TRAZA Estación ${esc(INFO.version)}</dd><dt>Datos</dt><dd><code>${esc(INFO.datos)}</code></dd></dl></div>`;
  $('#bEtqLibre').onclick = () => etiquetaTexto('Etiqueta libre', '');
  conectarStream(); pintarEquipoPozo($('#eqPozo'));
  $('#bBorrar754')?.addEventListener('click', borrar754);
  $('#bIdent')?.addEventListener('click', async ev => {
    ev.target.disabled = true;
    try { const i = await api('/api/754/identificar', { method: 'POST' }); $('#instr').textContent = `${i.modelo} · S/N ${i.serie} · firmware ${i.firmware}`; toast('754 identificado.'); }
    catch (er) { toast(er.message, true); } finally { ev.target.disabled = false; }
  });
}

/* ---------- Arranque ---------- */
(async () => {
  try {
    INFO = await api('/api/info');
    $('#franjaDev').hidden = !INFO.desarrollo && !INFO.soloLectura;
    if (INFO.soloLectura) $('#franjaDev').textContent = 'Modo validación: lee TRAZA, no envía ni cambia nada' + (INFO.desarrollo ? ' (TRAZA de pruebas)' : ' (TRAZA de producción)');
    YO = await api('/api/cp/yo');
    consultarTraza();
    $('#avatar').textContent = iniciales(YO.nombre);
    $('#nombre-sup').textContent = YO.nombre;
    $('#usuario-btn').title = `${YO.nombre} · ${ROL[YO.rol] || YO.rol}`;
    if (!YO.tecnico) toast('Su cuenta no tiene rol de técnico en Gestor CP: puede consultar, pero no preparar ni enviar pruebas.', true);
  } catch (e) { $('#avatar').textContent = '!'; $('#nombre-sup').textContent = 'Sin conexión con TRAZA'; toast(e.message, true); }
  pintarMenuUsuario();
  navegar();
  setInterval(refrescarEncabezado, 30000);
})();

/* ---------- Borrar pruebas del 754 (10-12-2026): al empezar o cerrar una ronda, para que no se mezclen con las guardadas ---------- */
async function borrar754() {
  toast('Leyendo el 754…');
  let m;
  try { m = await api('/api/presion/leer', { method: 'POST' }); } catch (e) { toast(e.message, true); return; }
  const serie = m.instrumento?.serie, res = m.resultados || [], tareas = (m.tareas || []).filter(n => n && n !== 'Estrategias');
  const sinReg = res.filter(r => !r.prueba);
  const fila = r => `<tr><td>${esc(r.nombre || '—')}</td><td>${esc(r.fecha || '')}</td><td>${esc(r.tipo || '')}</td><td>${r.prueba ? chip('ok', 'Registrada') : chip('aviso', 'Sin registrar')}</td></tr>`;
  dialogo(`Borrar pruebas del 754 · S/N ${serie}`, `
    <div class="sub" style="margin-bottom:8px">Use esto al empezar o al cerrar una ronda, para que las pruebas nuevas no se mezclen con las que ya estaban guardadas en el 754.
      Antes de borrar se guarda una copia completa de la memoria del 754 en esta PC.</div>
    <h3>Resultados guardados en el 754: ${res.length}</h3>
    ${res.length ? `<div class="tabla" style="max-height:220px;overflow:auto"><table><thead><tr><th>Prueba</th><th>Fecha</th><th>Tipo</th><th>En la Estación</th></tr></thead><tbody>${res.map(fila).join('')}</tbody></table></div>` : '<div class="vacio">No hay resultados guardados.</div>'}
    ${sinReg.length ? `<div class="aviso mal" style="margin-top:8px"><b>${sinReg.length} resultado(s) no están registrados en la Estación.</b> Si son de esta ronda, regístrelos primero («Banco Presión» → «Leer los resultados del 754»); si se borran, solo quedan en la copia de la PC.</div>` : ''}
    <h3 style="margin-top:12px">Tareas en el 754: ${tareas.length}</h3>
    <div class="sub">${tareas.length ? tareas.map(esc).join(' · ') : 'Ninguna.'}</div>
    <label style="flex-direction:row;align-items:center;gap:6px;margin-top:10px"><input type="checkbox" name="tareas"${tareas.length ? '' : ' disabled'}> Borrar también todas las tareas (quedan solo las estrategias de fábrica del 754)</label>`,
    {
      ok: 'Continuar…', ancho: '760px',
      alAceptar: async fd => {
        const conTareas = fd.get('tareas') === 'on';
        if (!res.length && !conTareas) throw new Error('No hay resultados que borrar. Marque «Borrar también todas las tareas» si quiere vaciar el 754.');
        setTimeout(() => dialogo('Confirmar el borrado del 754', `
          <div class="aviso mal">Se borrará del 754 <b>S/N ${esc(serie)}</b>: <b>${res.length} resultado(s)</b>${conTareas ? ` y <b>${tareas.length} tarea(s)</b>` : ' (las tareas se conservan)'}.
            En el 754 no se puede deshacer; queda la copia de la memoria en esta PC.</div>
          ${sinReg.length ? `<div class="aviso mal">${sinReg.length} de esos resultados no están registrados en la Estación.</div>` : ''}
          <label>Escriba <b>BORRAR</b> para confirmar<input name="conf" autocomplete="off" required></label>`,
          {
            ok: 'Borrar del 754',
            alAceptar: async fd2 => {
              if ((fd2.get('conf') || '').trim() !== 'BORRAR') throw new Error('Escriba BORRAR (en mayúsculas) para confirmar.');
              const r = await api('/api/754/limpiar', { json: { serie, tareas: conTareas, confirmacion: 'BORRAR' } });
              toast(r.verificado ? `754 ${serie}: se borraron ${r.resultadosBorrados} resultado(s)${conTareas ? ` y ${(r.quitar || []).length} tarea(s)` : ''}. Copia en ${r.respaldo}.`
                : `El 754 se escribió, pero la verificación no cuadró: revise la memoria del 754. Copia en ${r.respaldo}.`, !r.verificado);
              if (location.hash.startsWith('#/equipos')) navegar();
            },
          }), 0);
      },
    });
}
