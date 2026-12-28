/* TRAZA Estación · catálogo de temperatura (Gestor CT). Fase 5, etapa R3 (2026-12-09).
   Lo que la Estación de temperatura anterior tenía para los sensores y los tags (GestorCT\Estacion\wwwroot\paginas.js, app.js y preparar.js):
     #/sensores y #/sensores/<id>   catálogo de sensores (agrupado por tipo), ficha, alta y edición;
     #/tags/temperatura/<tid>       ficha del tag: sensor instalado, historial de pruebas con su informe y sensores que tuvo;
     cambio de sensor de un tag (instalaciones), informe de una prueba guardada en TRAZA y etiquetas sueltas (tag, sensor o texto libre).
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
// plantilla: datos con los que se propone un sensor NUEVO (p. ej. los técnicos del sensor que se reemplaza).
function formSensor(s, despues, plantilla = null) {
  dialogo(s ? 'Editar datos del sensor' : 'Registrar sensor', `<div class="sub" style="margin-bottom:8px">Los campos con * son obligatorios. Marca, modelo y serie son opcionales: escríbalos solo si el sensor los trae. Los datos quedan en TRAZA (Gestor CT).</div>
    ${camposSensorHtml(s || plantilla)}`, {
    ok: s ? 'Guardar cambios' : 'Registrar sensor', ancho: '820px',
    alAbrir: reglasRtd,
    alAceptar: async (fd, f) => {
      const o = leerCamposSensor(f);
      const r = s ? await ct('sensores/' + s.id, { method: 'PUT', json: { ...s, ...o } }) : await ct('sensores', { json: o });
      toast(s ? 'Datos del sensor actualizados.' : 'Sensor registrado.');
      await despues?.(r.sensor || r);
    }
  });
}

/* Cambio (o alta) del sensor instalado en un tag: un sensor libre o uno nuevo. El anterior queda en el historial del tag. */
async function cambiarSensorTag(t, s, despues) {
  const libres = (await ct('sensores?libres=true').catch(() => [])).filter(x => x.tipo === 'RTD' || !x.tipo);
  dialogo(`${s ? 'Cambiar' : 'Registrar'} el sensor de ${t.tag}`, `<div class="sub">${s ? `Sensor actual: ${esc(nombreSensor(s))} · ${serieValida(s.serie) ? esc(s.serie) : 'sin serie'} (n.º ${s.id}). Use esto solo si el sensor físico es <b>otro</b>: el actual queda en el historial del tag.` : 'Este tag todavía no tiene sensor en el Gestor CT.'}</div>
    <label>Sensor</label><select name="sensor"><option value="">— Registrar un sensor nuevo${s ? ' (con los mismos datos técnicos del actual)' : ''} —</option>
      ${libres.map(x => `<option value="${x.id}">${esc(nombreSensor(x))} · ${serieValida(x.serie) ? esc(x.serie) : 'sin serie'} (n.º ${x.id}, libre)</option>`).join('')}</select>
    <label>Motivo</label><input type="text" name="motivo" maxlength="200" placeholder="${s ? 'Reemplazo por falla, cambio de modelo…' : 'Alta inicial'}">`, {
    ok: 'Continuar', alAceptar: async fd => {
      const sid = fd.get('sensor'), motivo = String(fd.get('motivo') || '').trim() || (s ? 'Cambio de sensor' : 'Alta inicial');
      const instalar = async id => { await ct('instalaciones', { json: { tid: t.tid, sensor_id: Number(id), motivo } }); toast('Sensor registrado en el tag.'); await despues?.(); };
      if (sid) { await instalar(sid); return; }
      // Sensor nuevo: se proponen los datos técnicos del actual (tipo, R0, hilos, clase, dimensiones); marca, modelo y serie quedan vacíos.
      setTimeout(() => formSensor(null, r => instalar(r.id), s ? { ...s, fabricante: '', modelo: '', serie: '', notas: '' } : null), 0);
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
      <td><code>${esc(p.sensor_serie || '')}</code></td><td>${esc(p.tecnico_nombre || p.tecnico || '')}</td><td>${chipRes(p.resultado)}</td>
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
  const t = d.tag, actual = d.instalaciones.find(i => !i.hasta);
  v.innerHTML = `<div class="panel"><div class="cabecera"><div><h2>${esc(t.tag)} ${chipCal(t.estado_cal)}</h2><div class="sub">${esc(t.tid)} · ${esc(t.central)} ${esc(t.unidad_gen || '')} · ${esc(t.descripcion || '')}</div></div>
      <div class="fila"><button id="ftEtq">🏷 Etiqueta</button>${t.aplica === 0 ? '' : `<button class="primario" id="ftPrep">${asig?.en_ronda ? 'Preparar prueba' : 'Preparar prueba (fuera de ronda)…'}</button>`}</div></div>
    <div class="rejilla-temp">
      <div><h3 style="margin-top:0">Tag</h3><dl class="datos"><dt>Rango Historian</dt><dd>${t.min_eu ?? '—'} a ${t.max_eu ?? '—'} ${esc(t.unidad || '')}</dd>
        <dt>Ronda</dt><dd>${asig?.en_ronda ? esc(asig.ronda?.nombre || '') : '<span class="sub">No está en una ronda en curso asignada a usted</span>'}</dd>
        <dt>Última aprobada</dt><dd>${fDia(t.ultima_aprobada)}</dd><dt>Vence</dt><dd>${fDia(t.vence)}</dd>${t.aplica === 0 ? `<dt>No se verifica</dt><dd>${esc(t.motivo_no_aplica || '')}</dd>` : ''}</dl></div>
      <div><div class="cabecera"><h3 style="margin:0">Sensor instalado</h3><button class="chico" id="ftCambio">${actual ? 'Cambiar sensor…' : 'Registrar sensor…'}</button></div>
        ${actual ? `<dl class="datos"><dt>Sensor</dt><dd><a href="#/sensores/${actual.sensor_id}">${esc(nombreSensor(actual))}</a></dd><dt>Serie</dt><dd>${serieHtml(actual)}</dd>
          <dt>Tipo</dt><dd>${esc(actual.elemento || actual.tipo || '')}${actual.clase ? ' · clase ' + esc(actual.clase) : ''}</dd><dt>Desde</dt><dd>${fDia(actual.desde)}</dd></dl>` : '<div class="aviso mal">Sin sensor registrado.</div>'}</div>
    </div></div>
    ${d.pruebas.length ? `<div class="panel"><div class="cabecera"><h3 style="margin:0">Última prueba</h3><button data-infserv="${esc(d.pruebas[0].id)}">Informe</button></div><div id="ftUltima" class="informe-ct"><div class="vacio">Cargando gráficas…</div></div></div>` : ''}
    <div class="panel tabla"><h3 style="margin-top:0">Historial de pruebas</h3>${tablaPruebasServ(d.pruebas)}</div>
    <div class="panel tabla"><h3 style="margin-top:0">Sensores que tuvo este tag</h3>${d.instalaciones.length ? `<table><thead><tr><th>Desde</th><th>Hasta</th><th>Sensor</th><th>Serie</th><th>Motivo</th></tr></thead><tbody>
      ${d.instalaciones.map(i => `<tr class="clic" onclick="irA('#/sensores/${i.sensor_id}')"><td>${fDia(i.desde)}</td><td>${i.hasta ? fDia(i.hasta) : chip('ok', 'Instalado')}</td>
        <td>${esc(nombreSensor(i))}</td><td>${serieHtml(i)}</td><td>${esc(i.motivo || '')}${i.motivo_retiro ? `<div class="sub">Retiro: ${esc(i.motivo_retiro)}</div>` : ''}</td></tr>`).join('')}</tbody></table>` : '<div class="vacio">Sin registros.</div>'}</div>`;
  $('#ftPrep')?.addEventListener('click', () => irA('#/temperatura/preparar/' + enc(t.tid)));
  $('#ftCambio').onclick = async () => { const s = actual ? (await ct('sensores/' + actual.sensor_id)).sensor : null; cambiarSensorTag(t, s, () => navegar()); };
  $('#ftEtq').onclick = () => { const u = fechaEtq(t.ultima_aprobada); etiquetaTexto('Etiqueta del tag', { linea1: t.tag, linea3: u }); };
  enlazarInformes(v);
  if (d.pruebas.length) Promise.all([ct('pruebas/' + enc(d.pruebas[0].id) + '?muestras=true'), cargarInformeCt()])
    .then(([u]) => { const c = $('#ftUltima'); if (c) { const { pq, ex } = paqueteDeServidor(u); c.innerHTML = GestorCTInforme.compacto(pq, ex); } })
    .catch(e => { const c = $('#ftUltima'); if (c) c.innerHTML = `<div class="aviso mal">No se pudo cargar la prueba: ${esc(e.message)}</div>`; });
}

/* ================= Sensores ================= */
async function vSensores(v) {
  const lista = await ct('sensores');
  v.innerHTML = `<div class="panel"><div class="cabecera"><h2>Sensores de temperatura (Gestor CT)</h2><button class="primario" id="snNuevo">Nuevo sensor…</button></div>
      <input type="search" id="snQ" placeholder="Serie, fabricante, modelo o tag" style="max-width:360px" value="${esc(params().get('q') || '')}">
      <div class="sub" style="margin-top:6px">Agrupados por tipo (fabricante, modelo, elemento, hilos y clase). Clic en un tipo para ver sus sensores.</div></div>
    <div class="panel tabla" id="snLista"></div>`;
  $('#snNuevo').onclick = () => formSensor(null, s => irA('#/sensores/' + s.id));
  const pintar = () => {
    const q = $('#snQ').value.trim().toLowerCase();
    const fil = lista.filter(s => !q || `${s.serie} ${s.fabricante} ${s.modelo} ${s.elemento} ${s.tag} ${s.central}`.toLowerCase().includes(q));
    const grupos = [...fil.reduce((m, s) => { const k = [s.fabricante, s.modelo, s.elemento || s.tipo, s.hilos, s.clase].join('|'); (m.get(k) || m.set(k, []).get(k)).push(s); return m; }, new Map()).values()].sort((a, b) => b.length - a.length);
    $('#snLista').innerHTML = `<div class="sub" style="margin-bottom:6px">${grupos.length} tipos · ${fil.length} sensores</div><table><thead><tr><th>Tipo de sensor</th><th>Elemento</th><th>Clase</th><th class="num">Cantidad</th><th class="num">Instalados</th><th class="num">Libres</th></tr></thead><tbody>
      ${grupos.map((g, i) => { const s0 = g[0], inst = g.filter(s => s.tid).length;
        return `<tr class="clic" data-grupo="${i}"><td><span class="flecha">▸</span> <b>${esc(nombreSensor(s0))}</b></td><td>${esc(s0.elemento || s0.tipo || '')}${s0.hilos ? ` · ${s0.hilos} hilos` : ''}</td><td>${esc(s0.clase || '—')}</td>
          <td class="num"><b>${g.length}</b></td><td class="num">${inst}</td><td class="num">${g.length - inst || ''}</td></tr>
          <tr data-detalle="${i}" hidden><td colspan="6"><table><tbody>${g.map(s => `<tr class="clic" onclick="irA('#/sensores/${s.id}')"><td>${serieHtml(s)} <span class="sub">n.º ${s.id}</span></td>
            <td>${s.tid ? `<b>${esc(s.tag)}</b> · ${esc(s.central)}` : chip('info', 'Libre')}</td></tr>`).join('')}</tbody></table></td></tr>`; }).join('') || '<tr><td colspan="6" class="vacio">Sin sensores.</td></tr>'}</tbody></table>`;
    $('#snLista').querySelectorAll('tr[data-grupo]').forEach(tr => tr.onclick = () => { const d = $('#snLista').querySelector(`[data-detalle="${tr.dataset.grupo}"]`); d.hidden = !d.hidden; tr.querySelector('.flecha').textContent = d.hidden ? '▸' : '▾'; });
  };
  $('#snQ').oninput = pintar; pintar();
}
async function vSensor(v, id) {
  const d = await ct('sensores/' + id), s = d.sensor, inst = d.instalaciones.find(i => !i.hasta);
  const dd = (k, t, u = '') => s[k] != null && s[k] !== '' ? `<dt>${t}</dt><dd>${esc(s[k])}${u}</dd>` : '';
  v.innerHTML = `<div class="panel"><div class="cabecera"><div><h2>${esc(nombreSensor(s))} · ${serieHtml(s)} <span class="sub">n.º ${s.id}</span></h2><div class="sub">${inst ? `Instalado en <a href="#/tags/temperatura/${enc(inst.tid)}">${esc(inst.tag)}</a> · ${esc(inst.central)}` : 'Libre (sin tag)'}</div></div>
      <div class="fila"><a class="boton" href="#/sensores">← Sensores</a><button id="fsEditar">Editar datos…</button><button id="fsEtq">🏷 Etiqueta</button>
        ${inst ? '' : `<a class="boton primario" href="#/temperatura/preparar/libre?sensor=${s.id}">Prueba libre con este sensor</a>`}</div></div>
    <div class="rejilla-temp">
      <div><h3 style="margin-top:0">Datos del sensor</h3><dl class="datos"><dt>Tipo</dt><dd>${esc(TIPO_SENSOR[s.tipo] || s.tipo || '')}</dd>${dd('elemento', 'Elemento')}${dd('r0', 'R0', ' Ω')}${dd('hilos', 'Hilos')}
        ${dd('clase', 'Clase IEC 60751')}${dd('r_cable_ohm', 'R de cable', ' Ω')}${dd('cable_m', 'Largo del cable', ' m')}${s.diametro_vaina_mm ? `<dt>Diámetro de vaina</dt><dd>${esc(/^na$/i.test(s.diametro_vaina_mm) ? 'NA' : s.diametro_vaina_mm + ' mm')}</dd>` : ''}
        ${s.longitud_pulg ? `<dt>Longitud total</dt><dd>${esc(conPulg(s.longitud_pulg))}</dd>` : ''}${s.insercion_pulg ? `<dt>Inserción en la funda</dt><dd>${esc(conPulg(s.insercion_pulg))}</dd>` : ''}
        ${dd('material_vaina', 'Material vaina/funda')}${dd('cabezal', 'Cabezal')}${s.rango_min != null || s.rango_max != null ? `<dt>Rango</dt><dd>${s.rango_min ?? '—'} a ${s.rango_max ?? '—'} °C</dd>` : ''}${dd('notas', 'Notas')}</dl></div>
      <div><h3 style="margin-top:0">Dónde estuvo instalado</h3>${d.instalaciones.length ? `<table><tbody>${d.instalaciones.map(i => `<tr class="clic" onclick="irA('#/tags/temperatura/${enc(i.tid)}')">
        <td><b>${esc(i.tag)}</b><div class="sub">${esc(i.central)}</div></td><td>${fDia(i.desde)}</td><td>${i.hasta ? fDia(i.hasta) : chip('ok', 'Actual')}</td></tr>`).join('')}</tbody></table>` : '<div class="vacio">Nunca se instaló en un tag (sensor libre).</div>'}</div>
    </div></div>
    <div class="panel tabla"><h3 style="margin-top:0">Pruebas de este sensor</h3>${tablaPruebasServ(d.pruebas)}</div>`;
  $('#fsEditar').onclick = () => formSensor(s, () => navegar());
  $('#fsEtq').onclick = () => {
    const ap = (d.pruebas || []).filter(p => p.estado === 'aprobada').sort((a, b) => String(b.inicio).localeCompare(String(a.inicio)))[0];
    etiquetaTexto('Etiqueta del sensor', { linea1: inst?.tag || (serieValida(s.serie) ? 'S/N ' + s.serie : ''), linea3: fechaEtq(ap?.inicio) });
  };
  enlazarInformes(v);
}

RUTAS.push([/^#\/tags\/temperatura\/([^?]+)$/, vTempTag], [/^#\/temperatura\/tag\/([^?]+)$/, (v, tid) => location.replace("#/tags/temperatura/" + tid)], [/^#\/sensores$/, vSensores], [/^#\/sensores\/(\d+)$/, vSensor]);
