'use strict';
/* Gestor CT · Estación · Calibración del pozo (fase 1: verificación y caracterización del bloque; no escribe constantes del 9143).
   Página #/calibracion (desde Equipo):
     1. Patrón: la sonda de referencia que el 9143 tiene en CH1 (por su serie) y su certificado registrado en el servidor.
        Se comparan los coeficientes CVD cargados en el 9143 con los del certificado.
     2. Constantes del 9143 (solo lectura): TEMP 1–3, GRAD 1–3, REF1C0/REF1C100 y fechas.
     3. Nueva calibración: procedimiento de Fluke (33, 100, 200, 275, 350 °C subiendo y bajando; remojo 30 min; 40 lecturas cada 20 s;
        gradiente a 40 mm en 33/100/200/350 °C). Pide la confirmación del operador cuando hay que mover la sonda.
     4. Calibraciones guardadas en esta PC: informe, PDF y envío al servidor (solo con el patrón vigente y coeficientes iguales). */

const PRESETS_CAL = {
  fluke: { nombre: 'Procedimiento Fluke completo', puntos: '33; 100; 200; 275; 350', remojo_min: 30, lecturas: 40, intervalo_s: 20, gradiente_remojo_min: 30 },
  abreviado: { nombre: 'Abreviado (remojo 10 min)', puntos: '33; 100; 200; 275; 350', remojo_min: 10, lecturas: 30, intervalo_s: 10, gradiente_remojo_min: 10 },
  practica: { nombre: 'Práctica rápida (solo simulador)', puntos: '33; 100', remojo_min: 1, lecturas: 10, intervalo_s: 4, gradiente_remojo_min: 1, puntos_gradiente: '100' },
};
let calPatron = null, calConstantes = null, calLista = [], calClave = '', calPregunta = '';
const nf = (v, d = 3) => v == null || !isFinite(v) ? '—' : Number(v).toFixed(d);
const nfs = (v, d = 3) => v == null || !isFinite(v) ? '—' : (v > 0 ? '+' : '') + Number(v).toFixed(d);

async function pintarCalibracion() {
  const v = $('pgCalibracion');
  const c = estado?.calibracion;
  v.innerHTML = `<div class="migas"><a href="#/equipo">← Equipo</a></div>
    <div class="pg-cab"><h2>Calibración del pozo · verificación</h2>${estado?.simulado ? '<span class="pill warn">Simulador</span>' : ''}</div>
    <p class="nota">Verifica y caracteriza el bloque del 9143 con la sonda de referencia (CH1), según el procedimiento de Fluke (Technical Guide 914X, §7.5) y la guía EURAMET cg-13.
      Mide la desviación de la pantalla, la estabilidad, el gradiente axial y la histéresis, y calcula la incertidumbre. <b>No modifica las constantes del equipo.</b></p>
    <div id="calVivo"></div>
    <div class="dos-col" id="calPrep">
      <div class="tarjeta" id="calPatron"><h3>1 · Patrón de referencia (sonda en CH1)</h3><p class="nota">Cargando…</p></div>
      <div class="tarjeta" id="calConst"><h3>2 · Constantes del 9143 (solo lectura)</h3><p class="nota">Lea las constantes con el pozo conectado.</p>
        <div class="botones"><button id="calLeer">Leer del pozo</button></div></div>
    </div>
    <div class="tarjeta" id="calNueva"></div>
    <div class="tarjeta"><h3>Calibraciones guardadas en esta PC</h3><div id="calLista"><p class="nota">Cargando…</p></div></div>`;
  $('calLeer').onclick = leerConstantes;
  calClave = '';
  pintarVivo(); pintarNueva();
  await Promise.all([cargarPatron(), cargarListaCal()]);
  if (estado?.conectado && !calConstantes) leerConstantes();
}

/* ---------- 1. Patrón ---------- */
async function cargarPatron() {
  const serie = estado?.canales?.ch1Serie || calConstantes?.ref_serie || '';
  const box = $('calPatron'); if (!box) return;
  if (!serie) { box.innerHTML = '<h3>1 · Patrón de referencia (sonda en CH1)</h3><p class="nota">Conecte el pozo para leer la serie de la sonda de referencia (CH1).</p>'; return; }
  let ps = []; try { ps = await ct('patrones?serie=' + enc(serie)); } catch (e) { box.innerHTML = `<h3>1 · Patrón de referencia</h3><p class="no">${esc(e.message)}</p>`; return; }
  calPatron = ps[0] || null;
  const p = calPatron, hoy = new Date().toISOString().slice(0, 10);
  const vig = p && p.fecha_cal <= hoy && hoy <= p.vence;
  box.innerHTML = `<div class="cabecera-tarjeta"><h3>1 · Patrón de referencia (sonda en CH1)</h3>
      <button id="calPatronBtn">${p ? 'Registrar nuevo certificado…' : 'Registrar certificado…'}</button></div>
    <dl class="kv"><dt>Serie en el 9143</dt><dd class="mono">${esc(serie)} · ${esc(estado?.canales?.ch1Conv || calConstantes?.ref_conversion || '')}</dd>
    ${p ? `<dt>Sonda</dt><dd>${esc([p.fabricante, p.modelo].filter(Boolean).join(' ') || '—')}</dd>
      <dt>Certificado</dt><dd>${esc(p.certificado)} · ${esc(p.laboratorio)}</dd>
      <dt>Vigencia</dt><dd>${fechaCorta(p.fecha_cal)} – ${fechaCorta(p.vence)} <span class="pill ${vig ? 'ok' : 'err'}">${vig ? 'Vigente' : 'Vencido'}</span></dd>
      <dt>U (k = 2)</dt><dd>±${nf(p.u_k2)} °C</dd>` : '<dt>Certificado</dt><dd><span class="pill warn">No registrado</span></dd>'}</dl>
    ${p ? `<button type="button" class="enlace" id="calPatronEditar">Corregir los datos de este certificado</button>` : `<p class="nota">Sin el certificado se puede medir, pero el informe queda como <b>borrador</b> y no se puede enviar a aprobación.
      Busque el certificado de calibración de la sonda (laboratorio, fecha, vencimiento, U y coeficientes R0, α, δ, β).</p>`}
    <div id="calCoef"></div>`;
  $('calPatronBtn').onclick = () => formPatron(null, serie);
  const be = $('calPatronEditar'); if (be) be.onclick = () => formPatron(p, serie);
  pintarCoeficientes();
}
// Coeficientes CVD cargados en el 9143 contra los del certificado: si no coinciden, el 9143 convierte mal la referencia.
function pintarCoeficientes() {
  const box = $('calCoef'); if (!box) return;
  const k = calConstantes, p = calPatron;
  if (!k) { box.innerHTML = '<p class="nota">Lea las constantes del 9143 para comparar los coeficientes de la sonda con su certificado.</p>'; return; }
  const filas = [['R0 (Ω)', 'ref_r0', 'r0', 4], ['α', 'ref_alfa', 'alfa', 8], ['δ', 'ref_delta', 'delta', 5], ['β', 'ref_beta', 'beta', 5]];
  const igual = (a, b) => a != null && b != null && Math.abs(a - b) <= 2e-5 * Math.max(Math.abs(a), Math.abs(b)) + 1e-9;
  const todos = p && filas.every(([, a, b]) => igual(k[a], p[b]));
  box.innerHTML = `<table class="tabla compacta"><thead><tr><th>Coeficiente</th><th>En el 9143</th><th>Certificado</th><th></th></tr></thead><tbody>
    ${filas.map(([n, a, b, d]) => `<tr><td>${n}</td><td class="mono">${nf(k[a], d)}</td><td class="mono">${p ? nf(p[b], d) : '—'}</td>
      <td>${!p ? '' : igual(k[a], p[b]) ? '<span class="pill ok">✔</span>' : '<span class="pill err">✗</span>'}</td></tr>`).join('')}</tbody></table>
    ${p ? (todos ? '<p class="ok-txt">✔ Los coeficientes del 9143 coinciden con el certificado.</p>'
      : '<p class="no"><b>Los coeficientes no coinciden:</b> el 9143 está convirtiendo la referencia con valores distintos a los del certificado. Corríjalos en el 9143 (menú de la sonda de referencia) antes de calibrar; si no, la calibración no se podrá enviar.</p>') : ''}`;
}
function formPatron(p, serie) {
  const v = (k, d = '') => esc(p?.[k] ?? d);
  const fm = dialogoCT(p ? 'Corregir certificado del patrón' : 'Registrar certificado del patrón', `
    <p class="nota" style="margin:0 0 10px">Copie los datos del <b>certificado de calibración</b> de la sonda de referencia. Cada certificado nuevo se registra aparte (queda el historial).</p>
    <div class="ct-form">
      <fieldset><legend>Sonda</legend>
        <label>Fabricante<input name="fabricante" maxlength="60" value="${v('fabricante', 'Fluke')}"></label>
        <label>Modelo<input name="modelo" maxlength="60" value="${v('modelo')}"></label>
        <label class="obligatorio">N.º de serie<input name="serie" required maxlength="60" value="${v('serie', serie)}"></label></fieldset>
      <fieldset><legend>Certificado</legend>
        <label class="obligatorio">N.º de certificado<input name="certificado" required maxlength="80" value="${v('certificado')}"></label>
        <label class="obligatorio">Laboratorio<input name="laboratorio" required maxlength="120" value="${v('laboratorio')}"></label>
        <label class="obligatorio">Fecha de calibración<input name="fecha_cal" type="date" required value="${v('fecha_cal')}"></label>
        <label class="obligatorio">Vence<input name="vence" type="date" required value="${v('vence')}"></label>
        <label class="obligatorio">U (k = 2) en °C<input name="u_k2" required inputmode="decimal" value="${v('u_k2')}" placeholder="0.03"></label></fieldset>
      <fieldset><legend>Coeficientes Callendar-Van Dusen del certificado</legend>
        <label class="obligatorio">R0 (Ω)<input name="r0" required inputmode="decimal" value="${v('r0')}" placeholder="100.0213"></label>
        <label class="obligatorio">α (alfa)<input name="alfa" required inputmode="decimal" value="${v('alfa')}" placeholder="0.00392614"></label>
        <label class="obligatorio">δ (delta)<input name="delta" required inputmode="decimal" value="${v('delta')}" placeholder="1.4927"></label>
        <label class="obligatorio">β (beta)<input name="beta" required inputmode="decimal" value="${v('beta', '0')}"></label></fieldset>
      <label class="ancho">Notas<textarea name="notas" maxlength="1000">${v('notas')}</textarea></label>
    </div>
    ${calConstantes ? '<p class="nota">Tip: los coeficientes que tiene cargados el 9143 se muestran en la tabla de comparación; deben ser iguales a los del certificado.</p>' : ''}`, {
    ok: 'Guardar certificado', alGuardar: async fd => {
      const o = Object.fromEntries([...fd.entries()].map(([k2, x]) => [k2, String(x).trim()]));
      for (const k2 of ['u_k2', 'r0', 'alfa', 'delta', 'beta']) o[k2] = o[k2] === '' ? null : Number(o[k2].replace(',', '.'));
      o.conversion = 'CVD'; o.activo = true;
      p ? await ct('patrones/' + p.id, { method: 'PUT', json: o }) : await ct('patrones', { json: o });
      aviso('ok', 'Certificado del patrón guardado.', 3500);
      await cargarPatron();
    }
  });
  return fm;
}

/* ---------- 2. Constantes ---------- */
async function leerConstantes() {
  const b = $('calLeer'); if (b) { b.disabled = true; b.textContent = 'Leyendo…'; }
  try { calConstantes = await api('/api/calibracion/constantes'); }
  catch (e) { aviso('error', e.message); }
  finally { if (b) { b.disabled = false; b.textContent = 'Volver a leer'; } }
  pintarConstantes(); pintarCoeficientes();
  if (!calPatron) cargarPatron();
}
function pintarConstantes() {
  const box = $('calConst'); if (!box || !calConstantes) return;
  const k = calConstantes, fila = (n, vs) => `<tr><td>${n}</td><td class="mono">${vs.map(x => x == null ? '<span class="nota">sin respuesta</span>' : esc(x)).join(' · ')}</td></tr>`;
  box.innerHTML = `<div class="cabecera-tarjeta"><h3>2 · Constantes del 9143 (solo lectura)</h3><button id="calLeer">Volver a leer</button></div>
    <table class="tabla compacta"><tbody>
      ${fila('TEMP 1 / 2 / 3 (desfases a 35, 200 y 350 °C)', [k.temp1, k.temp2, k.temp3])}
      ${fila('GRAD 1 / 2 / 3 (gradiente axial)', [k.grad1, k.grad2, k.grad3])}
      ${fila('REF1C0 / REF1C100 (entrada CH1)', [k.ref1c0, k.ref1c100])}
      ${fila('Última calibración (bloque / lectora)', [k.cal_date_unit, k.cal_date_mod])}
    </tbody></table>
    <p class="nota">Leídas el ${new Date(k.leidas).toLocaleString()}. Quedan guardadas en cada calibración como "como se encontraron"; esta versión no las modifica.</p>`;
  $('calLeer').onclick = leerConstantes;
}

/* ---------- 3. Nueva calibración ---------- */
function pintarNueva() {
  const box = $('calNueva'); if (!box) return;
  if (estado?.calibracion?.activo) { box.hidden = true; return; }
  box.hidden = false;
  const sim = !!estado?.simulado, maxC = estado?.ajustes?.consignaMaxC ?? 200;
  box.innerHTML = `<h3>3 · Nueva calibración</h3>
    <form id="calForm" class="ct-form">
      <label class="ancho">Procedimiento<select name="preset">${Object.entries(PRESETS_CAL).filter(([k]) => k !== 'practica' || sim)
        .map(([k, p]) => `<option value="${k}">${esc(p.nombre)}</option>`).join('')}</select></label>
      <fieldset><legend>Puntos</legend>
        <label class="ancho">Puntos de calibración (°C)<input name="puntos" value="33; 100; 200; 275; 350"></label>
        <label class="check"><input type="checkbox" name="ida_y_vuelta" checked> Subiendo y bajando (histéresis)</label>
        <label>Remojo (min)<input name="remojo_min" type="number" min="1" max="120" value="30"></label>
        <label>Lecturas<input name="lecturas" type="number" min="10" max="200" value="40"></label>
        <label>Cada (s)<input name="intervalo_s" type="number" min="2" max="120" value="20"></label>
        <label>Espera máx. por punto (min)<input name="timeout_min" type="number" min="5" max="240" value="60"></label></fieldset>
      <fieldset><legend>Gradiente axial</legend>
        <label class="check"><input type="checkbox" name="gradiente" checked> Medir el gradiente (subiendo la sonda)</label>
        <label>En los puntos (°C)<input name="puntos_gradiente" value="33; 100; 200; 350"></label>
        <label>Altura (mm)<input name="gradiente_mm" type="number" min="10" max="80" value="40"></label>
        <label>Remojo en la altura (min)<input name="gradiente_remojo_min" type="number" min="1" max="120" value="30"></label>
        <label class="check ancho"><input type="checkbox" name="sonda_elemento_corto"> Uso una sonda de elemento corto (≤ 5 mm) para el gradiente</label></fieldset>
      <fieldset><legend>Condiciones</legend>
        <label>Inserto<input name="inserto" maxlength="80" placeholder="9143-INSx"></label>
        <label>Agujero de la referencia<input name="agujero" maxlength="80" placeholder="central"></label>
        <label>Ambiente (°C)<input name="ambiente_c" inputmode="decimal" placeholder="23"></label>
        <label>Al terminar<select name="al_terminar"><option value="apagar">Apagar el calentamiento</option><option value="mantener">Mantener la última consigna</option></select></label></fieldset>
      <label class="ancho">Observaciones<textarea name="notas" maxlength="1000"></textarea></label>
    </form>
    <div id="calPlan" class="nota"></div>
    ${maxC < 350 ? `<div class="aviso-fuera">El límite máximo de consigna está en <b>${maxC} °C</b>. Para calibrar hasta 350 °C súbalo en Equipo → Comunicación y metrología (o quite los puntos mayores).</div>` : ''}
    <div class="botones"><button class="primario" id="calIniciar">Iniciar calibración</button></div>`;
  const fm = $('calForm');
  fm.preset.onchange = () => {
    const p = PRESETS_CAL[fm.preset.value];
    for (const k of ['puntos', 'remojo_min', 'lecturas', 'intervalo_s', 'gradiente_remojo_min']) fm[k].value = p[k];
    fm.puntos_gradiente.value = p.puntos_gradiente || '33; 100; 200; 350';
    planCal();
  };
  fm.oninput = () => planCal();
  $('calIniciar').onclick = ev => confirmarEnBoton(ev.currentTarget, { etiqueta: '¿Iniciar? Clic de nuevo', detalle: 'El pozo se calentará por todos los puntos (hasta el mayor). Tiene que estar presente para mover la sonda cuando se le pida.' },
    async () => { try { await api('/api/calibracion/iniciar', configCal()); aviso('ok', 'Calibración iniciada.', 4000); pintarCalibracion(); } catch (e) { aviso('error', e.message, 9000); } });
  planCal();
}
function configCal() {
  const fm = $('calForm'), o = {};
  for (const el of fm.elements) {
    if (!el.name || el.name === 'preset') continue;
    o[toCamel(el.name)] = el.type === 'checkbox' ? el.checked : el.type === 'number' ? Number(el.value) : el.value;
  }
  o.ambienteC = o.ambienteC === '' ? null : Number(String(o.ambienteC).replace(',', '.'));
  return o;
}
const toCamel = s => s.replace(/_([a-z])/g, (_, c) => c.toUpperCase()).replace(/C$/, m => m);
// Plan y duración estimada: calentar ≈ 15 °C/min + 7 min de estabilización; enfriar ≈ 3 °C/min + 7 min; más remojo y registro.
async function planCal() {
  const box = $('calPlan'); if (!box) return;
  let pasos; try { pasos = await api('/api/calibracion/plan', configCal()); } catch (e) { box.innerHTML = `<span class="no">${esc(e.message)}</span>`; return; }
  const c = configCal(); let min = 0, t = 25;
  for (const p of pasos) {
    if (p.consigna !== t) { min += (p.consigna > t ? (p.consigna - t) / 15 : (t - p.consigna) / 3) + 7; t = p.consigna; }
    min += (p.tipo === 'gradiente' ? c.gradienteRemojoMin : c.remojoMin) + c.lecturas * c.intervaloS / 60;
  }
  const g = pasos.filter(p => p.tipo === 'gradiente').length;
  box.innerHTML = `<b>${pasos.length} pasos</b> (${pasos.length - g} de exactitud${g ? `, ${g} de gradiente` : ''}) · duración estimada <b>≈ ${Math.floor(min / 60)} h ${Math.round(min % 60)} min</b>
    · ${pasos.map(p => `${p.tipo === 'gradiente' ? '↑' + p.posicionMm + ' mm' : (p.sentido === 'sube' ? '▲' : '▼')} ${p.consigna}`).join(' · ')}`;
}

/* ---------- En curso: progreso y confirmaciones del operador ---------- */
function pintarVivo() {
  const box = $('calVivo'); if (!box) return;
  const c = estado?.calibracion;
  const prep = $('calPrep'), nueva = $('calNueva');
  if (prep) prep.hidden = !!c?.activo; if (nueva) nueva.hidden = !!c?.activo;
  if (!c?.activo) { box.innerHTML = c?.fase && !['inactivo'].includes(c.fase) && c.lecturas?.length ? `<div class="aviso-ok">Última calibración: ${esc(c.mensaje)}</div>` : ''; return; }
  const restan = c.hasta ? Math.max(0, (new Date(c.hasta) - Date.now()) / 1000) : null;
  const hechos = new Set((c.lecturas || []).map(l => l.n));
  box.innerHTML = `<div class="tarjeta cal-vivo">
    <div class="cabecera-tarjeta"><h3>Calibración en curso</h3><span class="pill ${c.pregunta ? 'warn' : 'info'}">${esc(c.fase)}</span>
      <button class="peligro" id="calDetener">Detener</button></div>
    ${c.pregunta ? `<div class="cal-pregunta"><b>Acción del operador:</b> ${esc(c.pregunta)}<div class="botones"><button class="primario" id="calConfirmar">Listo, continuar</button></div></div>`
      : `<p><b>${esc(c.mensaje)}</b>${restan != null ? ` · faltan ${hms(restan)}` : ''}</p>`}
    <div class="avance"><div class="avance-barra"><i style="width:${Math.round(100 * hechos.size / Math.max(1, c.pasos.length))}%"></i></div><span>${hechos.size} de ${c.pasos.length} pasos</span></div>
    <div class="tabla-scroll sin-limite"><table class="tabla compacta"><thead><tr><th>#</th><th>Paso</th><th>Consigna</th><th>Indicación</th><th>Referencia</th><th>Desviación</th><th>2σ ref.</th></tr></thead><tbody>
      ${c.pasos.map((p, i) => { const l = (c.lecturas || []).find(x => x.n === p.n);
        return `<tr class="${i === c.actual ? 'cal-actual' : ''}"><td>${p.n}</td><td>${p.tipo === 'gradiente' ? `Gradiente (sonda a ${p.posicionMm} mm)` : `Exactitud ${p.sentido === 'sube' ? '▲ subiendo' : '▼ bajando'}`}</td>
          <td>${p.consigna} °C</td><td>${l ? nf(l.indicacion) : i === c.actual ? '…' : ''}</td><td>${l ? nf(l.referencia) : ''}</td><td>${l ? `<b>${nfs(l.desviacion)}</b>` : ''}</td><td>${l ? nf(l.dosSigmaRef) : ''}</td></tr>`; }).join('')}
    </tbody></table></div>
    <p class="nota">La gráfica en vivo está en la página Prueba. La pantalla del pozo y la referencia se registran cada 2 s en la sesión.</p></div>`;
  $('calDetener').onclick = ev => confirmarEnBoton(ev.currentTarget, { etiqueta: '¿Detener? Clic de nuevo', detalle: 'Se detiene la calibración; lo medido queda guardado como calibración incompleta.' },
    () => api('/api/calibracion/detener', {}).catch(e => aviso('error', e.message)));
  const bc = $('calConfirmar'); if (bc) bc.onclick = () => api('/api/calibracion/confirmar', {}).catch(e => aviso('error', e.message));
}
// Refresco del avance y aviso sonoro cuando la calibración necesita al operador.
setInterval(() => {
  const c = estado?.calibracion; if (!c) return;
  if (c.pregunta && c.pregunta !== calPregunta) { try { pitidos(); } catch { } }
  calPregunta = c.pregunta || '';
  $('eqCalEstado').textContent = c.activo ? (c.pregunta ? 'Necesita al operador' : 'En curso') : 'Verificación';
  $('eqCalEstado').className = 'pill ' + (c.activo ? (c.pregunta ? 'warn' : 'info') : '');
  if (paginaActual !== 'calibracion') return;
  const clave = JSON.stringify([c.activo, c.fase, c.pregunta, c.actual, c.lecturas?.length, c.hasta ? Math.floor((new Date(c.hasta) - Date.now()) / 1000) : 0]);
  if (clave === calClave) return;
  const termino = calClave && JSON.parse(calClave)[0] && !c.activo;
  calClave = clave;
  if (termino) { pintarCalibracion(); return; }
  pintarVivo();
}, 1000);

/* ---------- 4. Calibraciones guardadas en esta PC ---------- */
const EST_CAL_LOCAL = { sin_enviar: ['Sin enviar', 'warn'], recibida: ['✔ Enviada', 'ok'], rechazada: ['Rechazada', 'err'] };
async function cargarListaCal() {
  const box = $('calLista'); if (!box) return;
  try { calLista = (await api('/api/calibracion')).lista; } catch (e) { box.innerHTML = `<p class="no">${esc(e.message)}</p>`; return; }
  box.innerHTML = calLista.length ? `<div class="tabla-scroll sin-limite"><table class="tabla compacta"><thead><tr><th>Fecha</th><th>Equipo</th><th>Terminación</th><th>Conformidad</th><th>Envío</th><th></th></tr></thead><tbody>
    ${calLista.map(e => { const [et, ec] = EST_CAL_LOCAL[e.estado] || [e.estado, ''];
      return `<tr><td>${new Date(e.inicio).toLocaleString()}${e.simulada ? ' <span class="pill">sim.</span>' : ''}</td><td class="mono">${esc(e.equipo)}</td><td>${esc(e.terminacion)}</td>
        <td>${e.conformidad ? `<span class="pill ${e.conformidad === 'conforme' ? 'ok' : 'err'}">${e.conformidad === 'conforme' ? 'Conforme' : 'No conforme'}</span>` : '—'}</td>
        <td><span class="pill ${ec}">${et}</span>${e.error ? `<div class="nota">${esc(e.error)}</div>` : ''}</td><td><button data-cal="${e.id}">Informe</button></td></tr>`; }).join('')}</tbody></table></div>`
    : '<p class="nota">Todavía no hay calibraciones del pozo en esta PC.</p>';
  box.querySelectorAll('[data-cal]').forEach(b => b.onclick = () => abrirCalibracion(b.dataset.cal));
}
let calInforme = null;
async function abrirCalibracion(id) {
  let paq; try { paq = await api('/api/calibracion/' + id); } catch (e) { aviso('error', e.message); return; }
  const e = calLista.find(x => x.id === id) || {};
  calInforme = { paq, ex: { tecnico: YO?.nombre, estado: paq.simulada ? 'simulada' : e.estado, hash: e.hash } };
  $('calTitulo').textContent = `Calibración del pozo · ${new Date(paq.inicio).toLocaleDateString()}`;
  $('calCuerpo').innerHTML = GestorCTInforme.htmlCalibracion(calInforme.paq, calInforme.ex);
  const vp = paq.verificacion_patron || {}, env = $('calEnvio'), be = $('btnCalEnviar');
  const listo = vp.listo || paq.simulada;
  be.hidden = e.estado === 'recibida'; be.disabled = !listo;
  env.hidden = false;
  env.className = 'envio ' + (e.estado === 'recibida' ? 'ok' : listo ? '' : 'warn');
  env.innerHTML = e.estado === 'recibida' ? `<b>✔ Enviada al servidor</b> el ${new Date(e.recibida).toLocaleString()} (huella verificada). El ingeniero la revisa en el Gestor CT.`
    : listo ? 'Revise el informe y envíelo al servidor para la aprobación del ingeniero.'
    : `<b>Borrador:</b> ${!vp.registrado ? 'registre el certificado del patrón (sonda de referencia).' : vp.vigente !== true ? 'el certificado del patrón no estaba vigente en la fecha de la calibración.' : 'los coeficientes de la sonda en el 9143 no coinciden con su certificado.'}`;
  be.onclick = async () => {
    be.disabled = true; be.textContent = 'Enviando…';
    try { await api(`/api/calibracion/${id}/enviar`, {}); aviso('ok', '✔ Calibración enviada: el servidor confirmó la recepción.', 6000); await cargarListaCal(); await abrirCalibracion(id); }
    catch (er) { aviso('error', er.message, 9000); }
    finally { be.textContent = 'Enviar al servidor'; }
  };
  if (!$('dlgCal').open) $('dlgCal').showModal();
  $('dlgCal').scrollTop = 0;
}
$('btnCalPdf').onclick = () => calInforme && GestorCTInforme.imprimirCalibracion(calInforme.paq, calInforme.ex);
$('btnCalCerrar').onclick = () => $('dlgCal').close();
