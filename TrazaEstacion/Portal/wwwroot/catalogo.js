/* TRAZA Estación · catálogo de temperatura (Gestor CT). Fase 5, etapa R3 (2026-12-09).
   Lo que la Estación de temperatura anterior tenía para los sensores y los tags (GestorCT\Estacion\wwwroot\paginas.js, app.js y preparar.js):
     #/tags/temperatura/<tid>       ficha del tag: datos de su sensor (con su historial) e historial de pruebas con su informe;
     informe de una prueba guardada en TRAZA y etiquetas sueltas (tag o texto libre).
     28-12-2026: ya no hay catálogo de sensores (#/sensores): los datos del sensor están en el tag (docs/PLAN_SENSORES_EN_TAG.md).
   Los datos viven en TRAZA (Gestor CT): esta página los lee y escribe a través del portal (/api/ct/…, con lista de rutas permitidas). */
'use strict';

/* ---------- Sensores: mismos campos, listas y reglas que la Estación anterior ---------- */
const TIPO_SENSOR = { RTD: 'RTD (termorresistencia)', TERMOPAR: 'Termopar', TRANSMISOR: 'Transmisor con sensor', CARATULA: 'Termómetro de carátula' };
const SUGERENCIAS = {
  mm: ['NA', '3', '4.5', '6', '6.35', '8', '9.5', '10', '12.7'],
  pulg: ['NA', '1/8', '1/4', '3/8', '1/2', '3/4', '1', '1 1/2', '2', '3', '4', '6', '8', '10', '12', '18', '24'],
  mat: ['Acero inoxidable 316', 'Acero inoxidable 304', 'Inconel 600', 'Latón', 'NA'],
  cab: ['Cabezal DIN B (aluminio)', 'Cabezal DIN A', 'Cabezal miniatura (MA)', 'Sin cabezal: cable de 3 conductores', 'Sin cabezal: cable de 4 conductores', 'Conector', 'NA']
};
const CAMPOS_SENSOR = [
  ['Identificación', [['tipo', 'Tipo', 'sel', true], ['elemento', 'Elemento (Pt100…)'], ['fabricante', 'Fabricante (si se conoce)'], ['modelo', 'Modelo (si se conoce)'], ['serie', 'N.º de serie (si el sensor la trae)']]],
  ['Eléctrico', [['r0', 'R0 (Ω)', 'r0', true], ['hilos', 'Hilos', 'hilos', true], ['clase', 'Clase IEC 60751', 'clase', true], ['r_cable_ohm', 'R de cable a restar (Ω)', 'n'], ['cable_m', 'Largo del cable (m)', 'n']]],
  ['Dimensiones', [['diametro_vaina_mm', 'Diámetro de vaina (mm)', 'mm'], ['longitud_pulg', 'Longitud total (pulg)', 'pulg'], ['insercion_pulg', 'Long. de inserción en la funda (pulg)', 'pulg'], ['material_vaina', 'Material vaina / funda', 'mat'], ['cabezal', 'Cabezal', 'cab']]],
  ['Operación', [['rango_min', 'Rango mín. (°C)', 'n'], ['rango_max', 'Rango máx. (°C)', 'n']]]];
const CAMPOS_NUM = ['r0', 'hilos', 'r_cable_ohm', 'cable_m', 'rango_min', 'rango_max'];
const CAMPOS_EDITABLES = [...CAMPOS_SENSOR.flatMap(([, cs]) => cs.map(c => c[0])), 'notas'];
// Marca, modelo y serie son OPCIONALES desde el 30-11-2026 (en planta casi nunca se encuentran): el seguimiento es por tag.
const serieValida = s => !!s && !/^(N\.?\s*\/?\s*A\.?\d*|S\s*\/?\s*N|-+|—|GEN-.*)$/i.test(String(s).trim());
const nombreSensor = s => [s?.fabricante, s?.modelo].filter(Boolean).join(' ') || (s?.elemento ? `${s.elemento} sin marca ni modelo` : 'Sensor sin marca ni modelo');
const serieHtml = s => serieValida(s?.serie) ? `<code>${esc(s.serie)}</code>` : '<span class="sub">sin serie</span>';
const conPulg = v => v == null || v === '' ? '' : /^na$/i.test(String(v)) ? 'NA' : `${v} pulg`;
const EST_CAL = { al_dia: ['ok', 'Al día'], por_vencer: ['aviso', 'Por vencer'], vencido: ['mal', 'Vencido'], sin_prueba: ['info', 'Sin prueba'], no_aplica: ['info', 'No aplica'] };
const chipCal = e => chip(...(EST_CAL[e] || ['info', e || '—']));
const REV_CT = { recibida: ['por_aprobar', 'Por aprobar'], aprobada: ['aprobada', 'Aprobada'], rechazada: ['rechazada', 'Rechazada'], simulada: ['sim', 'Simulada'] };
const chipRev = p => chip(...(REV_CT[p.estado] || ['info', p.estado]));

function campoSensor([k, et, tipo = 't', req], s, soloLectura = false) {
  const val = s?.[k] ?? (k === 'tipo' ? 'RTD' : '');
  const ro = soloLectura ? ' readonly title="Para otro sensor físico use «Es otro sensor (cambio)»"' : '';
  const sel = ops => `<select name="${k}" ${req ? 'required' : ''}><option value=""></option>${ops.map(([v, t]) => `<option value="${esc(v)}" ${String(val) === String(v) ? 'selected' : ''}>${esc(t)}</option>`).join('')}</select>`;
  const ctl = tipo === 'sel' ? sel(Object.entries(TIPO_SENSOR)) : tipo === 'r0' ? sel([[100, '100 Ω (Pt100)'], [1000, '1000 Ω (Pt1000)']])
    : tipo === 'hilos' ? sel([[2, '2 hilos'], [3, '3 hilos'], [4, '4 hilos']])
    : tipo === 'clase' ? sel([['AA', 'AA'], ['A', 'A'], ['B', 'B'], ['C', 'C'], ['Estándar', 'Estándar (menos exigente que C)'], ['NA', 'NA (no aplica)']])
    : SUGERENCIAS[tipo] ? `<input name="${k}" list="dl-${k}" value="${esc(val)}" ${req ? 'required' : ''} maxlength="80"${ro} ${tipo === 'pulg' ? 'placeholder="0.25, 1/4 o NA"' : tipo === 'mm' ? 'placeholder="6, 6.35 o NA"' : ''}><datalist id="dl-${k}">${SUGERENCIAS[tipo].map(o => `<option value="${esc(o)}">`).join('')}</datalist>`
    : `<input name="${k}" ${tipo === 'n' ? 'inputmode="decimal"' : ''} value="${esc(val)}" ${req ? 'required' : ''} maxlength="80"${ro}>`;
  return `<label class="${req ? 'obligatorio' : ''}">${esc(et)}${req ? ' *' : ''}${ctl}</label>`;
}
// Bloque con todos los campos del sensor (formulario de alta/edición y «Datos técnicos» de Preparar).
function camposSensorHtml(s, { serieFija = false } = {}) {
  return `<div class="campos-sensor">${CAMPOS_SENSOR.map(([g, cs]) => `<fieldset><legend>${esc(g)}</legend>${cs.map(c => campoSensor(c, s, serieFija && c[0] === 'serie')).join('')}</fieldset>`).join('')}
    <label class="ancho">Notas del sensor<textarea name="notas" maxlength="1000">${esc(s?.notas || '')}</textarea></label></div>`;
}
function leerCamposSensor(f) {
  const o = {};
  for (const k of CAMPOS_EDITABLES) o[k] = String(f.querySelector(`[name="${k}"]`)?.value ?? '').trim();
  for (const k of CAMPOS_NUM) o[k] = o[k] === '' ? null : Number(o[k].replace(',', '.'));
  return o;
}
const sensorCambio = (o, s) => CAMPOS_EDITABLES.some(k => String(o[k] ?? '') !== String(s?.[k] ?? ''));
// R0, hilos y clase solo son obligatorios para RTD.
function reglasRtd(f) {
  const tipo = f.querySelector('[name=tipo]'); if (!tipo) return;
  const ap = () => ['r0', 'hilos', 'clase'].forEach(k => { const x = f.querySelector(`[name=${k}]`); if (x) x.required = tipo.value === 'RTD'; });
  tipo.addEventListener('change', ap); ap();
}
/* Datos del sensor en el tag (28-12-2026, docs/PLAN_SENSORES_EN_TAG.md): ya no hay catálogo de sensores. El tag guarda los datos de su
   sensor en TRAZA; «Actualizar datos del sensor» pide el motivo y cada cambio queda en el historial del tag. */
const MOTIVO_SENSOR = { alta: 'Alta', correccion: 'Corrección de un dato', reemplazo: 'Se reemplazó el sensor', otro: 'Otro', prueba_libre: 'Prueba libre asociada', correccion_prueba: 'Corrección de una prueba' };
const ETQ_SENSOR = Object.fromEntries(CAMPOS_SENSOR.flatMap(([, cs]) => cs.map(([k, et]) => [k, et])).concat([['notas', 'Notas']]));
function cambiosSensorTxt(h) {
  let a = {}, d = {}; try { a = JSON.parse(h.antes_json || '{}') || {}; d = JSON.parse(h.despues_json || '{}') || {}; } catch { }
  if (!h.antes_json) return '<span class="sub">Datos iniciales del sensor</span>';
  const c = Object.keys(ETQ_SENSOR).filter(k => String(a[k] ?? '') !== String(d[k] ?? ''));
  return c.length ? c.map(k => `<div><b>${esc(ETQ_SENSOR[k])}</b>: ${esc(a[k] ?? '—')} → ${esc(d[k] ?? '—')}</div>`).join('') : '<span class="sub">Sin cambios en los datos</span>';
}
// Campos del motivo (obligatorio cuando el tag ya tiene datos del sensor).
const camposMotivoHtml = () => `<fieldset><legend>Motivo del cambio</legend>
  <label class="obligatorio">Motivo *<select name="motivo" required><option value=""></option><option value="correccion">Corrección de un dato</option><option value="reemplazo">Se reemplazó el sensor</option><option value="otro">Otro</option></select></label>
  <label>Comentario<input name="comentario" maxlength="1000" placeholder="Obligatorio si el motivo es «Otro»"></label></fieldset>`;
function reglasMotivo(f) {
  const mot = f.querySelector('[name=motivo]'), com = f.querySelector('[name=comentario]');
  if (mot) mot.onchange = () => { com.required = mot.value === 'otro'; com.closest('label').classList.toggle('obligatorio', com.required); };
}
// Guarda los datos del sensor en el tag (TRAZA valida, guarda el historial y no deja la misma marca + serie en dos tags).
async function guardarSensorTag(t, o, motivo, comentario) {
  return ct(`tags/${enc(t.tid)}/sensor`, { method: 'PUT', json: { sensor: o, motivo: motivo || null, comentario: comentario || null } });
}
function formSensor(s, t, despues) {
  dialogo(s ? `Actualizar datos del sensor · ${t.tag}` : `Datos del sensor · ${t.tag}`, `<div class="sub" style="margin-bottom:8px">Los campos con * son obligatorios. Marca, modelo y serie son opcionales: escríbalos solo si el sensor los trae. Los datos quedan en el tag, en TRAZA (Gestor CT).</div>
    ${s ? camposMotivoHtml() : ''}${camposSensorHtml(s)}`, {
    ok: s ? 'Guardar cambios' : 'Registrar datos del sensor', ancho: '820px',
    alAbrir: f => { reglasRtd(f); reglasMotivo(f); },
    alAceptar: async (fd, f) => {
      const r = await guardarSensorTag(t, leerCamposSensor(f), fd.get('motivo'), String(fd.get('comentario') || '').trim());
      toast(s ? 'Datos del sensor actualizados.' : 'Datos del sensor registrados.');
      await despues?.(r);
    }
  });
}

/* ---------- Informe de una prueba guardada en TRAZA (cualquier prueba del historial) ---------- */
const jsonSeguro = s => { try { return s ? JSON.parse(s) : null; } catch { return null; } };
function paqueteDeServidor(d) {
  const p = d.prueba;
  const pq = { id: p.id, tipo: p.tipo, momento: p.momento, inicio: p.inicio, fin: p.fin, terminacion: p.terminacion, simulada: !!p.simulada, estacion: p.estacion,
    version_estacion: p.version_estacion, equipo: jsonSeguro(p.equipo_json) || {}, config: jsonSeguro(p.config_json) || {}, sensor: jsonSeguro(p.sensor_json) || d.sensor || {},
    clase_objetivo: p.clase_objetivo, resultado: p.resultado, notas: p.notas, fuera_ronda: !!p.fuera_ronda, motivo_fuera_ronda: p.motivo_fuera_ronda,
    ficha: jsonSeguro(p.ficha_json), puntos: d.puntos, muestras: d.muestras || [] };
  const ex = { tag: p.tag_nombre, tid: p.tid, central: p.central, descripcion: p.tag_descripcion, tecnico: p.tecnico_nombre || p.tecnico, ronda: p.ronda_nombre,
    estado: p.estado, revisor: p.revisor_nombre || p.revisor, revisada: p.revisada, observaciones_ingeniero: p.observaciones, hash: p.hash,
    urlFoto: n => `/api/ct/pruebas/${p.id}/fotos/${n}` };
  return { pq, ex };
}
async function abrirInformeServidor(id) {
  let d; try { [d] = await Promise.all([ct('pruebas/' + enc(id) + '?muestras=true'), cargarInformeCt()]); } catch (e) { toast(e.message, true); return; }
  const { pq, ex } = paqueteDeServidor(d);
  dialogo(`Informe · ${d.prueba.tag_nombre || 'Prueba libre'}`, `<div class="acciones" style="margin:0 0 8px"><button type="button" id="isPdf">🖨 Imprimir / PDF</button></div><div class="informe-ct">${GestorCTInforme.html(pq, ex)}</div>`,
    { ok: null, ancho: '1000px', alAbrir: () => { $('#isPdf').onclick = () => GestorCTInforme.imprimir(pq, ex); } });
}
function tablaPruebasServ(ps) {
  if (!ps?.length) return '<div class="vacio">Sin pruebas registradas.</div>';
  return `<table><thead><tr><th>Fecha</th><th>Tipo</th><th>Sensor</th><th>Técnico</th><th>Resultado</th><th>Revisión</th><th></th></tr></thead><tbody>
    ${ps.map(p => `<tr><td>${fFecha(p.inicio)}</td><td>${esc(TIPO_T[p.tipo] || p.tipo)}${p.momento ? ' · ' + esc(MOMENTO[p.momento] || p.momento) : ''}${p.fuera_ronda ? ' ' + chip('aviso', 'fuera de ronda') : ''}</td>
      <td>${p.sensor_serie ? `<code>${esc(p.sensor_serie)}</code>` : '<span class="sub">sin serie</span>'}</td><td>${esc(p.tecnico_nombre || p.tecnico || '')}</td><td>${chipRes(p.resultado)}</td>
      <td>${chipRev(p)}${p.observaciones ? `<div class="sub">${esc(p.observaciones)}</div>` : ''}</td><td><button class="chico" data-infserv="${esc(p.id)}">Informe</button></td></tr>`).join('')}</tbody></table>`;
}
const enlazarInformes = v => v.querySelectorAll('[data-infserv]').forEach(b => b.onclick = ev => { ev.stopPropagation(); abrirInformeServidor(b.dataset.infserv); });

/* ---------- Etiqueta con texto propio (tag, sensor o libre): la misma impresora y vista previa que la de una prueba ---------- */
async function etiquetaTexto(titulo, def) {
  let est; try { est = await api('/api/etiqueta/estado'); } catch (e) { est = { lista: false, mensaje: e.message }; }
  dialogo(titulo, `${est.lista && est.conectada === false ? `<div class="aviso">${esc(est.mensaje)} Si imprime, la etiqueta queda en la cola y sale al conectarla.</div>` : ''}${est.lista ? `<div class="sub">Impresora ${esc(est.impresora)} · ${esc(est.papel || '')}</div>` : `<div class="aviso mal">Impresora no disponible: ${esc(est.mensaje || est.impresora || '')}</div>`}
    <label>Línea 1</label><input type="text" name="l1" maxlength="60" value="${esc(def.linea1 || '')}">
    <label>Línea 2</label><input type="text" name="l2" maxlength="40" value="${esc(def.linea2 ?? 'Verificado el:')}">
    <label>Línea 3</label><div class="fila"><input type="text" name="l3" maxlength="40" value="${esc(def.linea3 || '')}" style="flex:1"><button type="button" class="chico" id="etHoy">Hoy</button></div>
    <div class="fila" style="margin-top:6px"><label style="color:inherit"><input type="checkbox" name="marco" checked> Marco</label><label>Copias</label><input type="number" name="copias" min="1" max="5" value="1" style="width:70px"></div>
    <div class="etiqueta-vista"><img id="vistaEt" alt="Vista previa"></div><div class="sub" id="letraEt"></div>`, {
    ok: est.lista ? 'Imprimir' : null,
    alAbrir: f => {
      const vista = async () => {
        const u = `/api/etiqueta/vista.png?l1=${enc(f.l1.value)}&l2=${enc(f.l2.value)}&l3=${enc(f.l3.value)}&marco=${f.marco.checked}`;
        try { const r = await fetch(u); if (r.ok) { $('#vistaEt').src = URL.createObjectURL(await r.blob()); $('#letraEt').textContent = r.headers.get('X-Letra-Legible') === '0' ? 'Aviso: el texto queda con letra muy pequeña.' : ''; } } catch { }
      };
      $('#etHoy').onclick = () => { f.l3.value = new Date().toLocaleDateString('es-CR', { day: '2-digit', month: '2-digit', year: 'numeric' }); vista(); };
      f.oninput = () => { clearTimeout(f.h); f.h = setTimeout(vista, 250); }; vista();
    },
    alAceptar: async fd => { await api('/api/etiqueta/imprimir', { json: { linea1: fd.get('l1'), linea2: fd.get('l2'), linea3: fd.get('l3'), marco: !!fd.get('marco'), copias: Number(fd.get('copias')) } }); toast('Etiqueta enviada a la impresora.'); }
  });
}
const fechaEtq = iso => iso ? new Date(iso.length === 10 ? iso + 'T12:00:00' : iso).toLocaleDateString('es-CR', { day: '2-digit', month: '2-digit', year: 'numeric' }) : '';

/* ================= Ficha del tag de temperatura ================= */
async function vTempTag(v, tid) {
  const [d, asig] = await Promise.all([ct('tags/' + enc(tid)), ct(`tags/${enc(tid)}/asignacion`).catch(() => null)]);
  const t = d.tag, s = d.sensor;
  const dd = (k, et, u = '') => s?.[k] != null && s[k] !== '' ? `<dt>${et}</dt><dd>${esc(s[k])}${u}</dd>` : '';
  v.innerHTML = `<div class="panel"><div class="cabecera"><div><h2>${esc(t.tag)} ${chipCal(t.estado_cal)}</h2><div class="sub">${esc(t.tid)} · ${esc(t.central)} ${esc(t.unidad_gen || '')} · ${esc(t.descripcion || '')}</div></div>
      <div class="fila"><button id="ftEtq">🏷 Etiqueta</button>${t.aplica === 0 ? '' : `<button class="primario" id="ftPrep">${asig?.en_ronda ? 'Preparar prueba' : 'Preparar prueba (fuera de ronda)…'}</button>`}${volverAnterior('#/tags/temperatura', 'Tags')}</div></div>
    <div class="rejilla-temp">
      <div><h3 style="margin-top:0">Tag</h3><dl class="datos"><dt>Rango Historian</dt><dd>${t.min_eu ?? '—'} a ${t.max_eu ?? '—'} ${esc(t.unidad || '')}</dd>
        <dt>Ronda</dt><dd>${asig?.en_ronda ? esc(asig.ronda?.nombre || '') : '<span class="sub">No está en una ronda en curso asignada a usted</span>'}</dd>
        <dt>Última aprobada</dt><dd>${fDia(t.ultima_aprobada)}</dd><dt>Vence</dt><dd>${fDia(t.vence)}</dd>${t.aplica === 0 ? `<dt>No se verifica</dt><dd>${esc(t.motivo_no_aplica || '')}</dd>` : ''}</dl></div>
      <div><div class="cabecera"><h3 style="margin:0">Datos del sensor</h3><button class="chico" id="ftSensor">${s ? 'Actualizar datos del sensor…' : 'Registrar datos del sensor…'}</button></div>
        ${s ? `<dl class="datos"><dt>Sensor</dt><dd>${esc(nombreSensor(s))}</dd><dt>Serie</dt><dd>${serieHtml(s)}</dd>
          <dt>Tipo</dt><dd>${esc(TIPO_SENSOR[s.tipo] || s.tipo || '')} ${esc(s.elemento || '')}</dd>${dd('r0', 'R0', ' Ω')}${dd('hilos', 'Hilos')}${dd('clase', 'Clase IEC 60751')}
          ${dd('r_cable_ohm', 'R de cable', ' Ω')}${dd('cable_m', 'Largo del cable', ' m')}${s.diametro_vaina_mm ? `<dt>Diámetro de vaina</dt><dd>${esc(/^na$/i.test(s.diametro_vaina_mm) ? 'NA' : s.diametro_vaina_mm + ' mm')}</dd>` : ''}
          ${s.longitud_pulg ? `<dt>Longitud total</dt><dd>${esc(conPulg(s.longitud_pulg))}</dd>` : ''}${s.insercion_pulg ? `<dt>Inserción en la funda</dt><dd>${esc(conPulg(s.insercion_pulg))}</dd>` : ''}
          ${dd('material_vaina', 'Material vaina/funda')}${dd('cabezal', 'Cabezal')}${s.rango_min != null || s.rango_max != null ? `<dt>Rango</dt><dd>${s.rango_min ?? '—'} a ${s.rango_max ?? '—'} °C</dd>` : ''}${dd('notas', 'Notas')}
          <dt>Instalado desde</dt><dd>${fDia(s.desde)}</dd></dl>` : '<div class="aviso mal">Este tag todavía no tiene los datos de su sensor: regístrelos antes de la primera prueba.</div>'}</div>
    </div></div>
    ${d.pruebas.length ? `<div class="panel"><div class="cabecera"><h3 style="margin:0">Última prueba</h3><button data-infserv="${esc(d.pruebas[0].id)}">Informe</button></div><div id="ftUltima" class="informe-ct"><div class="vacio">Cargando gráficas…</div></div></div>` : ''}
    <div class="panel tabla"><h3 style="margin-top:0">Historial de pruebas</h3>${tablaPruebasServ(d.pruebas)}</div>
    <div class="panel tabla"><h3 style="margin-top:0">Historial del sensor en este tag</h3>${(d.historial || []).length ? `<table><thead><tr><th>Fecha</th><th>Motivo</th><th>Cambios</th><th>Registró</th></tr></thead><tbody>
      ${d.historial.map(h => `<tr><td>${fDia(h.fecha)}</td><td>${esc(MOTIVO_SENSOR[h.motivo] || h.motivo)}${h.comentario ? `<div class="sub">${esc(h.comentario)}</div>` : ''}</td>
        <td>${cambiosSensorTxt(h)}</td><td>${esc(h.por_nombre || h.por || '')}</td></tr>`).join('')}</tbody></table>` : '<div class="vacio">Sin registros.</div>'}</div>`;
  $('#ftPrep')?.addEventListener('click', () => irA('#/temperatura/preparar/' + enc(t.tid)));
  $('#ftSensor').onclick = () => formSensor(s, t, () => navegar());
  $('#ftEtq').onclick = () => { const u = fechaEtq(t.ultima_aprobada); etiquetaTexto('Etiqueta del tag', { linea1: t.tag, linea3: u }); };
  enlazarInformes(v);
  if (d.pruebas.length) Promise.all([ct('pruebas/' + enc(d.pruebas[0].id) + '?muestras=true'), cargarInformeCt()])
    .then(([u]) => { const c = $('#ftUltima'); if (c) { const { pq, ex } = paqueteDeServidor(u); c.innerHTML = GestorCTInforme.compacto(pq, ex); } })
    .catch(e => { const c = $('#ftUltima'); if (c) c.innerHTML = `<div class="aviso mal">No se pudo cargar la prueba: ${esc(e.message)}</div>`; });
}

RUTAS.push([/^#\/tags\/temperatura\/([^?]+)$/, vTempTag], [/^#\/temperatura\/tag\/([^?]+)$/, (v, tid) => location.replace("#/tags/temperatura/" + tid)], [/^#\/sensores(\/\d+)?$/, () => location.replace('#/tags')]);   // 28-12-2026: sin catálogo de sensores
