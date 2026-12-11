/* TRAZA Estación · pozo Fluke 9143 en «Equipos» y calibración del pozo. Fase 5, etapa R3 (2026-12-09).
   Lo que la Estación de temperatura anterior tenía en Equipo y en #/calibracion (GestorCT\Estacion\wwwroot\app.js y calibracion.js):
     - Equipos: agente del pozo, conexión, comunicación y metrología, sesión (CSV, nueva sesión), historial de sesiones y eventos.
     - #/temperatura/calibracion: verificación y caracterización del bloque con la sonda de referencia (fase 1: NO escribe constantes del 9143),
       patrón (certificado en Gestor CT), constantes del 9143 (solo lectura), asistente, calibraciones guardadas, informe y envío a TRAZA. */
'use strict';
const nf = (v, d = 3) => v == null || !isFinite(v) ? '—' : Number(v).toFixed(d);
const nfs = (v, d = 3) => v == null || !isFinite(v) ? '—' : (v > 0 ? '+' : '') + Number(v).toFixed(d);
const hms = s => { s = Math.max(0, Math.round(s)); const h = Math.floor(s / 3600), m = Math.floor(s % 3600 / 60); return h ? `${h} h ${String(m).padStart(2, '0')} min` : m ? `${m} min ${String(s % 60).padStart(2, '0')} s` : `${s} s`; };

/* ================= Equipos: el pozo ================= */
async function pintarEquipoPozo(box) {
  let e;
  try { e = await pz('estado'); } catch (er) { box.innerHTML = `<div class="panel"><h2>Pozo Fluke 9143 (agente)</h2><div class="aviso mal">${esc(er.message)}</div></div>`; return; }
  const coms = await api('/api/puertos').catch(() => null);
  const a = e.ajustes || {}, c = e.canales || {}, ocup = e.barrido?.activo || e.calibracion?.activo;
  box.innerHTML = `<div class="panel"><div class="cabecera"><h2>Pozo Fluke 9143 (agente)</h2>
      <div class="fila"><a class="boton" href="#/temperatura">Banco Temperatura</a><a class="boton primario" href="#/temperatura/calibracion">Calibración del pozo</a></div></div>
    <dl class="datos"><dt>Agente</dt><dd>${esc(INFO.agentePozo || '')} · ${ocup ? chip('aviso', e.barrido?.activo ? 'Prueba en curso' : 'Calibración en curso') : chip('info', 'En marcha')}</dd>
      <dt>Equipo</dt><dd>${e.conectado ? `${esc(e.idn)}${e.simulado ? ' · ' + chip('sim', 'Simulador') : ` · ${esc(a.puerto)}`}` : `${chip('mal', 'Desconectado')}${coms && a.puerto ? `<div class="sub">${coms.includes(a.puerto) ? `El cable está en ${esc(a.puerto)}: conéctelo con «Conectar» en Banco Temperatura.` : a.puerto === 'auto' ? 'No se detectó el cable del pozo: conéctelo.' : `${esc(a.puerto)} no existe en esta PC: conecte el cable del pozo.`}</div>` : ''}`}</dd>
      ${e.conectado ? `<dt>Referencia (CH1)</dt><dd>${c.ch1Serie ? `<code>${esc(c.ch1Serie)}</code> · ` : ''}${esc(c.ch1Conv || '')}${c.ch1R0 != null ? ` · R0 ${nf(c.ch1R0, 4)} Ω` : ''}</dd><dt>Sensor (CH2)</dt><dd>${esc(c.ch2Conv || '')}</dd>` : ''}
      ${a.correccionCh2Ohm > 0 ? `<dt>Corrección CH2</dt><dd>${e.correccionCh2Ohm > 0 ? chip('aviso', `Se restan ${nf(e.correccionCh2Ohm, 2)} Ω al sensor`) : chip('info', `Configurada para el 9143 ${esc(a.correccionCh2Serie || '')}: no aplica a este equipo`)}<div class="sub">${esc(a.correccionCh2Origen || '')}${a.correccionCh2Fecha ? ' · desde ' + esc(a.correccionCh2Fecha) : ''}${a.correccionCh2IncertC ? ` · U ±${nf(a.correccionCh2IncertC, 2)} °C` : ''}. Va en cada prueba y en su informe.</div></dd>` : ''}
      <dt>Sesión</dt><dd>${esc((e.archivoSesion || '—').split(/[\\/]/).pop())} · ${e.muestras} muestras</dd>${e.ultimoError ? `<dt>Último error</dt><dd class="mal-txt">${esc(e.ultimoError)}</dd>` : ''}</dl>
    <div class="acciones" style="justify-content:flex-start"><button id="eqConfig">Comunicación y metrología…</button><button id="eqHist">Historial de sesiones…</button>
      <a class="boton" href="/api/pozo/sesion.csv">Exportar sesión CSV</a><button id="eqNueva" ${ocup ? 'disabled title="Hay una prueba o calibración en curso"' : ''}>Nueva sesión</button></div>
    ${POZO.avisos.length ? `<h3>Eventos</h3><div class="sub">${POZO.avisos.slice(0, 15).map(x => `<div class="${x.nivel === 'error' ? 'mal-txt' : ''}">${fFecha(x.hora)} · ${esc(x.texto)}</div>`).join('')}</div>` : ''}</div>`;
  $('#eqConfig').onclick = () => configPozo(e);
  $('#eqHist').onclick = historialSesiones;
  $('#eqNueva').onclick = async () => { try { await pz('sesion/nueva', { method: 'POST' }); toast('Sesión nueva.'); pintarEquipoPozo(box); } catch (er) { toast(er.message, true); } };
}
// Comunicación (puerto, velocidad, terminador) y metrología (exactitud, resolución, k, U de la referencia, muestreo, ventana, límites).
function configPozo(e) {
  const a = e.ajustes || {}, ocup = e.barrido?.activo || e.calibracion?.activo;
  const n = (k, t, paso = 'any') => `<label>${t}<input type="number" name="${k}" step="${paso}" value="${a[k] ?? ''}"></label>`;
  dialogo('Pozo: comunicación y metrología', `${ocup ? '<div class="aviso">Hay una prueba o calibración en curso: los cambios se pueden ver, pero no guardar.</div>' : ''}
    <fieldset class="campos-t"><legend>Comunicación (se aplica al conectar)</legend>
      <label>Puerto<input name="puerto" value="${esc(a.puerto || 'COM6')}" maxlength="10" style="width:100px"></label>${n('baudios', 'Baudios', 1)}
      <label>Terminador<select name="terminador">${['CRLF', 'CR', 'LF'].map(x => `<option ${x === a.terminador ? 'selected' : ''}>${x}</option>`).join('')}</select></label>${n('timeoutMs', 'Tiempo máx. (ms)', 1)}</fieldset>
    <fieldset class="campos-t"><legend>Adquisición</legend>${n('periodoMuestreoMs', 'Muestreo (ms)', 1)}${n('ventanaEstadisticaS', 'Ventana estadística (s)', 1)}
      ${n('criterioEstabilidadC', 'Estable p-p ≤ (°C)')}${n('tiempoEstableS', 'Durante (s)', 1)}${n('criterioSensorC', 'Error del sensor estable ± (°C)')}</fieldset>
    <fieldset class="campos-t"><legend>Metrología (incertidumbre tipo B)</legend>${n('exactitudEquipoC', 'Exactitud del 9143 (°C)')}${n('resolucionC', 'Resolución (°C)')}
      ${n('factorK', 'Factor k')}${n('incertReferenciaC', 'U (k=2) de la referencia (°C)')}</fieldset>
    <fieldset class="campos-t"><legend>Seguridad</legend>${n('consignaMinC', 'Consigna mínima (°C)')}${n('consignaMaxC', 'Consigna máxima (°C)')}</fieldset>
    <div class="sub">La resistencia de cable de CH2 la define el sensor de la prueba (Gestor CT).</div>`, {
    ok: ocup ? null : 'Guardar', ancho: '760px',
    alAceptar: async (fd, f) => {
      const o = { ...a };
      for (const el of f.elements) if (el.name && el.name in a) o[el.name] = el.type === 'number' ? Number(el.value) : el.value;
      await pz('ajustes', { json: o }); toast('Ajustes del pozo guardados.'); navegar();
    }
  });
}
async function historialSesiones() {
  const ss = await pz('sesiones').catch(() => []);
  dialogo('Historial de sesiones del pozo', `<div class="fila"><select id="hSesion" style="flex:1">${ss.map(s => {
      const dur = (new Date(s.modificado) - new Date(s.inicio)) / 1000, tags = [...new Set(s.pruebas.map(p => p.tag || 'prueba libre'))];
      return `<option value="${esc(s.nombre)}">${fFecha(s.inicio)} · ${hms(dur)}${s.simulado ? ' · simulado' : ''}${s.actual ? ' · ACTUAL' : ''} · ${s.pruebas.length ? `${s.pruebas.length} prueba(s): ${esc(tags.slice(0, 2).join(', '))}${tags.length > 2 ? '…' : ''}` : 'sin pruebas'}</option>`;
    }).join('') || '<option value="">(no hay sesiones guardadas)</option>'}</select><a class="boton" id="hDescargar">Descargar CSV</a></div>
    <div class="sub" id="hResumen" style="margin:6px 0"></div><canvas id="hTemp" class="grafica-t"></canvas><canvas id="hErr" class="grafica-t chica"></canvas><div id="hPruebas"></div>`, {
    ok: null, ancho: '1000px',
    alAbrir: () => {
      const cargar = async () => {
        const nom = $('#hSesion').value; if (!nom) return;
        const s = ss.find(x => x.nombre === nom);
        $('#hDescargar').href = '/api/pozo/sesiones/' + enc(nom); $('#hDescargar').download = nom;
        $('#hPruebas').innerHTML = s.pruebas.length ? `<table><thead><tr><th>Hora</th><th>Tag</th><th>Sensor</th><th>Técnico</th><th>Resultado</th></tr></thead><tbody>${s.pruebas.map(p => `<tr class="clic" onclick="document.querySelector('#dlg').close();irA('#/prueba/${p.id}')">
            <td>${fFecha(p.inicio)}</td><td>${p.tag ? `<b>${esc(p.tag)}</b> · ${esc(p.central || '')}` : '<i>Prueba libre</i>'}</td><td>${esc(p.sensor)}</td><td>${esc(p.tecnicoNombre || '—')}</td><td>${chipRes(p.resultado)}</td></tr>`).join('')}</tbody></table>`
          : '<div class="sub">En esta sesión no se hizo ninguna prueba: son solo datos del pozo (monitoreo, ajustes o calentamiento).</div>';
        const txt = await (await fetch('/api/pozo/sesiones/' + enc(nom))).text();
        const filas = txt.replace(/^﻿/, '').trim().split(/\r?\n/), cab = filas.shift().split(';');
        const ix = n => cab.indexOf(n), val = (c, i) => { if (i < 0 || c[i] === undefined || c[i] === '') return null; const x = parseFloat(c[i]); return isFinite(x) ? x : null; };
        const [iT, iTemp, iSp, iRef, iUut] = ['t_s', 'temp_C', 'consigna_C', 'ref_C', 'uut_C'].map(ix);
        const D = [[], [], [], []], E = [];
        for (const fl of filas) {
          const c = fl.split(';'), t = val(c, iT); if (t === null) continue;
          [iTemp, iSp, iRef, iUut].forEach((k, j) => { const y = val(c, k); if (y !== null) D[j].push([t, y]); });
          const r = val(c, iRef), u = val(c, iUut); if (r !== null && u !== null) E.push([t, u - r]);
        }
        const k = colores();
        dibujar($('#hTemp'), [{ datos: D[1], color: k.consigna, guion: true, ancho: 1.2 }, { datos: D[0], color: k.bloque, ancho: 2 }, { datos: D[2], color: k.ref }, { datos: D[3], color: k.uut }]);
        $('#hErr').hidden = !E.length; if (E.length) dibujar($('#hErr'), [{ datos: E, color: k.err }], { minRango: 0.2 });
        const tt = D[0].map(p => p[1]), dur = D[0].length ? D[0].at(-1)[0] - D[0][0][0] : 0;
        $('#hResumen').textContent = `${filas.length} muestras · duración ${hms(dur)}` + (tt.length ? ` · bloque ${Math.min(...tt).toFixed(3)} – ${Math.max(...tt).toFixed(3)} °C` : '')
          + (E.length ? ` · error del sensor medio ${fSig(E.reduce((x, p) => x + p[1], 0) / E.length, 3)} °C` : '');
      };
      $('#hSesion').onchange = cargar; setTimeout(cargar, 50);
    }
  });
}

/* ================= Calibración del pozo ================= */
const PRESETS_CAL = {
  fluke: { nombre: 'Procedimiento Fluke completo', puntos: '33; 100; 200; 275; 350', remojo_min: 30, lecturas: 40, intervalo_s: 20, gradiente_remojo_min: 30 },
  abreviado: { nombre: 'Abreviado (remojo 10 min)', puntos: '33; 100; 200; 275; 350', remojo_min: 10, lecturas: 30, intervalo_s: 10, gradiente_remojo_min: 10 },
  practica: { nombre: 'Práctica rápida (solo simulador)', puntos: '33; 100', remojo_min: 1, lecturas: 10, intervalo_s: 4, gradiente_remojo_min: 1, puntos_gradiente: '100' },
};
const EST_CAL_LOCAL = { sin_enviar: ['aviso', 'Sin enviar'], recibida: ['ok', '✔ Enviada'], rechazada: ['mal', 'Rechazada'] };
const toCamel = s => s.replace(/_([a-z])/g, (_, c) => c.toUpperCase());
async function vCalibracion(v) {
  conectarStream();
  const e = await pz('estado'); POZO.est = e;
  let patron = null, constantes = null, clave = '';
  v.innerHTML = `<div class="panel"><div class="cabecera"><h2>Calibración del pozo · verificación ${e.simulado ? chip('sim', 'Simulador') : ''}</h2><a class="boton" href="#/equipos">← Equipos</a></div>
      <div class="sub">Verifica y caracteriza el bloque del 9143 con la sonda de referencia (CH1), según el procedimiento de Fluke (Technical Guide 914X, §7.5) y la guía EURAMET cg-13.
      Mide la desviación de la pantalla, la estabilidad, el gradiente axial y la histéresis, y calcula la incertidumbre. <b>No modifica las constantes del equipo.</b></div></div>
    <div id="calVivo"></div>
    <div class="rejilla-temp" id="calPrep"><div class="panel" id="calPatron"><h3 style="margin-top:0">1. Patrón de referencia (sonda en CH1)</h3><div class="sub">Cargando…</div></div>
      <div class="panel" id="calConst"><h3 style="margin-top:0">2. Constantes del 9143 (solo lectura)</h3><div class="sub">Lea las constantes con el pozo conectado.</div><button id="calLeer">Leer del pozo</button></div></div>
    <div class="panel" id="calNueva"></div>
    <div class="panel tabla"><h3 style="margin-top:0">Calibraciones guardadas en esta PC</h3><div id="calLista"><div class="sub">Cargando…</div></div></div>`;
  $('#calLeer').onclick = leerConstantes;

  async function cargarPatron() {
    const est = POZO.est, serie = est?.canales?.ch1Serie || constantes?.ref_serie || '', box = $('#calPatron'); if (!box) return;
    if (!serie) { box.innerHTML = '<h3 style="margin-top:0">1. Patrón de referencia (sonda en CH1)</h3><div class="sub">Conecte el pozo para leer la serie de la sonda de referencia (CH1).</div>'; return; }
    let ps = []; try { ps = await ct('patrones?serie=' + enc(serie)); } catch (er) { box.innerHTML = `<h3 style="margin-top:0">1. Patrón de referencia</h3><div class="aviso mal">${esc(er.message)}</div>`; return; }
    patron = ps[0] || null;
    const p = patron, hoy = new Date().toISOString().slice(0, 10), vig = p && p.fecha_cal <= hoy && hoy <= p.vence;
    box.innerHTML = `<div class="cabecera"><h3 style="margin:0">1. Patrón de referencia (sonda en CH1)</h3><button class="chico" id="calPatronBtn">${p ? 'Registrar nuevo certificado…' : 'Registrar certificado…'}</button></div>
      <dl class="datos"><dt>Serie en el 9143</dt><dd><code>${esc(serie)}</code> · ${esc(est?.canales?.ch1Conv || constantes?.ref_conversion || '')}</dd>
      ${p ? `<dt>Sonda</dt><dd>${esc([p.fabricante, p.modelo].filter(Boolean).join(' ') || '—')}</dd><dt>Certificado</dt><dd>${esc(p.certificado)} · ${esc(p.laboratorio)}</dd>
        <dt>Vigencia</dt><dd>${fDia(p.fecha_cal)} – ${fDia(p.vence)} ${chip(vig ? 'ok' : 'mal', vig ? 'Vigente' : 'Vencido')}</dd><dt>U (k = 2)</dt><dd>± ${nf(p.u_k2)} °C</dd>` : `<dt>Certificado</dt><dd>${chip('aviso', 'No registrado')}</dd>`}</dl>
      ${p ? '<button type="button" class="chico" id="calPatronEditar">Corregir los datos de este certificado</button>' : `<div class="sub">Sin el certificado se puede medir, pero el informe queda como <b>borrador</b> y no se puede enviar a aprobación.
        Busque el certificado de calibración de la sonda (laboratorio, fecha, vencimiento, U y coeficientes R0, α, δ, β).</div>`}
      <div id="calCoef"></div>`;
    $('#calPatronBtn').onclick = () => formPatron(null, serie);
    $('#calPatronEditar')?.addEventListener('click', () => formPatron(p, serie));
    pintarCoeficientes();
  }
  // Coeficientes CVD cargados en el 9143 contra los del certificado: si no coinciden, el 9143 convierte mal la referencia.
  function pintarCoeficientes() {
    const box = $('#calCoef'); if (!box) return;
    const k = constantes, p = patron;
    if (!k) { box.innerHTML = '<div class="sub">Lea las constantes del 9143 para comparar los coeficientes de la sonda con su certificado.</div>'; return; }
    const filas = [['R0 (Ω)', 'ref_r0', 'r0', 4], ['α', 'ref_alfa', 'alfa', 8], ['δ', 'ref_delta', 'delta', 5], ['β', 'ref_beta', 'beta', 5]];
    const igual = (a, b) => a != null && b != null && Math.abs(a - b) <= 2e-5 * Math.max(Math.abs(a), Math.abs(b)) + 1e-9;
    const todos = p && filas.every(([, a, b]) => igual(k[a], p[b]));
    box.innerHTML = `<table><thead><tr><th>Coeficiente</th><th class="num">En el 9143</th><th class="num">Certificado</th><th></th></tr></thead><tbody>
      ${filas.map(([n, a, b, d]) => `<tr><td>${n}</td><td class="num">${nf(k[a], d)}</td><td class="num">${p ? nf(p[b], d) : '—'}</td><td>${!p ? '' : igual(k[a], p[b]) ? '<span class="ok-txt">✓</span>' : '<span class="mal-txt">✗</span>'}</td></tr>`).join('')}</tbody></table>
      ${p ? (todos ? '<div class="ok-txt">✔ Los coeficientes del 9143 coinciden con el certificado.</div>'
        : '<div class="aviso mal"><b>Los coeficientes no coinciden:</b> el 9143 está convirtiendo la referencia con valores distintos a los del certificado. Corríjalos en el 9143 (menú de la sonda de referencia) antes de calibrar; si no, la calibración no se podrá enviar.</div>') : ''}`;
  }
  function formPatron(p, serie) {
    const val = (k, d = '') => esc(p?.[k] ?? d);
    dialogo(p ? 'Corregir certificado del patrón' : 'Registrar certificado del patrón', `<div class="sub" style="margin-bottom:8px">Copie los datos del <b>certificado de calibración</b> de la sonda de referencia. Cada certificado nuevo se registra aparte (queda el historial).</div>
      <fieldset class="campos-t"><legend>Sonda</legend><label>Fabricante<input name="fabricante" maxlength="60" value="${val('fabricante', 'Fluke')}"></label>
        <label>Modelo<input name="modelo" maxlength="60" value="${val('modelo')}"></label><label>N.º de serie *<input name="serie" required maxlength="60" value="${val('serie', serie)}"></label></fieldset>
      <fieldset class="campos-t"><legend>Certificado</legend><label>N.º de certificado *<input name="certificado" required maxlength="80" value="${val('certificado')}"></label>
        <label>Laboratorio *<input name="laboratorio" required maxlength="120" value="${val('laboratorio')}"></label>
        <label>Fecha de calibración *<input name="fecha_cal" type="date" required value="${val('fecha_cal')}"></label><label>Vence *<input name="vence" type="date" required value="${val('vence')}"></label>
        <label>U (k = 2) en °C *<input name="u_k2" required inputmode="decimal" value="${val('u_k2')}" placeholder="0.03"></label></fieldset>
      <fieldset class="campos-t"><legend>Coeficientes Callendar-Van Dusen del certificado</legend>
        <label>R0 (Ω) *<input name="r0" required inputmode="decimal" value="${val('r0')}" placeholder="100.0213"></label><label>α (alfa) *<input name="alfa" required inputmode="decimal" value="${val('alfa')}" placeholder="0.00392614"></label>
        <label>δ (delta) *<input name="delta" required inputmode="decimal" value="${val('delta')}" placeholder="1.4927"></label><label>β (beta) *<input name="beta" required inputmode="decimal" value="${val('beta', '0')}"></label></fieldset>
      <label>Notas</label><textarea name="notas" maxlength="1000">${val('notas')}</textarea>`, {
      ok: 'Guardar certificado', ancho: '820px',
      alAceptar: async fd => {
        const o = Object.fromEntries([...fd.entries()].map(([k2, x]) => [k2, String(x).trim()]));
        for (const k2 of ['u_k2', 'r0', 'alfa', 'delta', 'beta']) o[k2] = o[k2] === '' ? null : Number(o[k2].replace(',', '.'));
        o.conversion = 'CVD'; o.activo = true;
        p ? await ct('patrones/' + p.id, { method: 'PUT', json: o }) : await ct('patrones', { json: o });
        toast('Certificado del patrón guardado.'); await cargarPatron();
      }
    });
  }
  async function leerConstantes() {
    const b = $('#calLeer'); if (b) { b.disabled = true; b.textContent = 'Leyendo…'; }
    try { constantes = await pz('calibracion/constantes'); } catch (er) { toast(er.message, true); }
    finally { if (b?.isConnected) { b.disabled = false; b.textContent = 'Volver a leer'; } }
    pintarConstantes(); pintarCoeficientes(); if (!patron) cargarPatron();
  }
  function pintarConstantes() {
    const box = $('#calConst'); if (!box || !constantes) return;
    const k = constantes, fila = (n, vs) => `<tr><td>${n}</td><td>${vs.map(x => x == null ? '<span class="sub">sin respuesta</span>' : `<code>${esc(x)}</code>`).join(' · ')}</td></tr>`;
    box.innerHTML = `<div class="cabecera"><h3 style="margin:0">2. Constantes del 9143 (solo lectura)</h3><button class="chico" id="calLeer">Volver a leer</button></div>
      <table><tbody>${fila('TEMP 1 / 2 / 3 (desfases a 35, 200 y 350 °C)', [k.temp1, k.temp2, k.temp3])}${fila('GRAD 1 / 2 / 3 (gradiente axial)', [k.grad1, k.grad2, k.grad3])}
        ${fila('REF1C0 / REF1C100 (entrada CH1)', [k.ref1c0, k.ref1c100])}${fila('Última calibración (bloque / lectora)', [k.cal_date_unit, k.cal_date_mod])}</tbody></table>
      <div class="sub">Leídas el ${fFecha(k.leidas)}. Quedan guardadas en cada calibración «como se encontraron»; esta versión no las modifica.</div>`;
    $('#calLeer').onclick = leerConstantes;
  }
  function pintarNueva() {
    const box = $('#calNueva'), est = POZO.est; if (!box) return;
    if (est?.calibracion?.activo) { box.hidden = true; return; }
    box.hidden = false;
    const sim = !!est?.simulado, maxC = est?.ajustes?.consignaMaxC ?? 200;
    box.innerHTML = `<h3 style="margin-top:0">3. Nueva calibración</h3>
      <form id="calForm"><label>Procedimiento</label><select name="preset">${Object.entries(PRESETS_CAL).filter(([k]) => k !== 'practica' || sim).map(([k, p]) => `<option value="${k}">${esc(p.nombre)}</option>`).join('')}</select>
        <fieldset class="campos-t"><legend>Puntos</legend><label style="flex:1">Puntos de calibración (°C)<input name="puntos" value="33; 100; 200; 275; 350"></label>
          <label><input type="checkbox" name="ida_y_vuelta" checked> Subiendo y bajando (histéresis)</label>
          <label>Remojo (min)<input name="remojo_min" type="number" min="1" max="120" value="30"></label><label>Lecturas<input name="lecturas" type="number" min="10" max="200" value="40"></label>
          <label>Cada (s)<input name="intervalo_s" type="number" min="2" max="120" value="20"></label><label>Espera máx. por punto (min)<input name="timeout_min" type="number" min="5" max="240" value="60"></label></fieldset>
        <fieldset class="campos-t"><legend>Gradiente axial</legend><label><input type="checkbox" name="gradiente" checked> Medir el gradiente (subiendo la sonda)</label>
          <label>En los puntos (°C)<input name="puntos_gradiente" value="33; 100; 200; 350"></label><label>Altura (mm)<input name="gradiente_mm" type="number" min="10" max="80" value="40"></label>
          <label>Remojo en la altura (min)<input name="gradiente_remojo_min" type="number" min="1" max="120" value="30"></label>
          <label><input type="checkbox" name="sonda_elemento_corto"> Uso una sonda de elemento corto (≤ 5 mm) para el gradiente</label></fieldset>
        <fieldset class="campos-t"><legend>Condiciones</legend><label>Inserto<input name="inserto" maxlength="80" placeholder="9143-INSx"></label><label>Agujero de la referencia<input name="agujero" maxlength="80" placeholder="central"></label>
          <label>Ambiente (°C)<input name="ambiente_c" inputmode="decimal" placeholder="23"></label>
          <label>Al terminar<select name="al_terminar"><option value="apagar">Apagar el calentamiento</option><option value="mantener">Mantener la última consigna</option></select></label></fieldset>
        <label>Observaciones</label><textarea name="notas" maxlength="1000"></textarea></form>
      <div id="calPlan" class="sub" style="margin-top:6px"></div>
      ${maxC < 350 ? `<div class="aviso">El límite máximo de consigna está en <b>${maxC} °C</b>. Para calibrar hasta 350 °C súbalo en Equipos → Comunicación y metrología (o quite los puntos mayores).</div>` : ''}
      <div class="acciones"><button class="primario" id="calIniciar" ${est?.conectado && !est?.barrido?.activo ? '' : 'disabled title="Conecte el pozo (y sin una prueba en curso)"'}>Iniciar calibración</button></div>`;
    const fm = $('#calForm');
    fm.preset.onchange = () => {
      const p = PRESETS_CAL[fm.preset.value];
      for (const k of ['puntos', 'remojo_min', 'lecturas', 'intervalo_s', 'gradiente_remojo_min']) fm[k].value = p[k];
      fm.puntos_gradiente.value = p.puntos_gradiente || '33; 100; 200; 350'; planCal();
    };
    fm.oninput = planCal;
    $('#calIniciar').onclick = () => dialogo('Iniciar la calibración', '<div class="sub">El pozo se calentará por todos los puntos (hasta el mayor). Tiene que estar presente para mover la sonda cuando se le pida.</div>',
      { ok: 'Iniciar', alAceptar: async () => { POZO.est = await pz('calibracion/iniciar', { json: configCal() }); toast('Calibración iniciada.'); navegar(); } });
    planCal();
  }
  function configCal() {
    const fm = $('#calForm'), o = {};
    for (const el of fm.elements) { if (!el.name || el.name === 'preset') continue; o[toCamel(el.name)] = el.type === 'checkbox' ? el.checked : el.type === 'number' ? Number(el.value) : el.value; }
    o.ambienteC = o.ambienteC === '' ? null : Number(String(o.ambienteC).replace(',', '.'));
    return o;
  }
  // Plan y duración estimada: calentar ≈ 15 °C/min + 7 min de estabilización; enfriar ≈ 3 °C/min + 7 min; más remojo y registro.
  async function planCal() {
    const box = $('#calPlan'); if (!box) return;
    let pasos; try { pasos = await pz('calibracion/plan', { json: configCal() }); } catch (er) { box.innerHTML = `<span class="mal-txt">${esc(er.message)}</span>`; return; }
    const c = configCal(); let min = 0, t = 25;
    for (const p of pasos) {
      if (p.consigna !== t) { min += (p.consigna > t ? (p.consigna - t) / 15 : (t - p.consigna) / 3) + 7; t = p.consigna; }
      min += (p.tipo === 'gradiente' ? c.gradienteRemojoMin : c.remojoMin) + c.lecturas * c.intervaloS / 60;
    }
    const g = pasos.filter(p => p.tipo === 'gradiente').length;
    box.innerHTML = `<b>${pasos.length} pasos</b> (${pasos.length - g} de exactitud${g ? `, ${g} de gradiente` : ''}) · duración estimada <b>≈ ${Math.floor(min / 60)} h ${Math.round(min % 60)} min</b>
      · ${pasos.map(p => `${p.tipo === 'gradiente' ? '↑' + p.posicionMm + ' mm' : (p.sentido === 'sube' ? '▲' : '▼')} ${p.consigna}`).join(' · ')}`;
  }
  function pintarVivo() {
    const box = $('#calVivo'); if (!box) return;
    const c = POZO.est?.calibracion;
    $('#calPrep').hidden = !!c?.activo; $('#calNueva').hidden = !!c?.activo;
    if (!c?.activo) { box.innerHTML = c?.fase && c.fase !== 'inactivo' && c.lecturas?.length ? `<div class="aviso ok">Última calibración: ${esc(c.mensaje)}</div>` : ''; return; }
    const restan = c.hasta ? Math.max(0, (new Date(c.hasta) - Date.now()) / 1000) : null, hechos = new Set((c.lecturas || []).map(l => l.n));
    box.innerHTML = `<div class="panel"><div class="cabecera"><h3 style="margin:0">Calibración en curso ${chip(c.pregunta ? 'aviso' : 'info', c.fase)}</h3><button class="peligro" id="calDetener">Detener</button></div>
      ${c.pregunta ? `<div class="aviso mal"><b>Acción del operador:</b> ${esc(c.pregunta)}<div class="acciones"><button class="primario" id="calConfirmar">Listo, continuar</button></div></div>`
        : `<div><b>${esc(c.mensaje)}</b>${restan != null ? ` · faltan ${hms(restan)}` : ''}</div>`}
      <div class="barra-av"><span style="width:${Math.round(100 * hechos.size / Math.max(1, c.pasos.length))}%"></span></div><div class="sub">${hechos.size} de ${c.pasos.length} pasos</div>
      <table><thead><tr><th>#</th><th>Paso</th><th class="num">Consigna</th><th class="num">Indicación</th><th class="num">Referencia</th><th class="num">Desviación</th><th class="num">2σ ref.</th></tr></thead><tbody>
        ${c.pasos.map((p, i) => { const l = (c.lecturas || []).find(x => x.n === p.n);
          return `<tr${i === c.actual ? ' class="actual-t"' : ''}><td>${p.n}</td><td>${p.tipo === 'gradiente' ? `Gradiente (sonda a ${p.posicionMm} mm)` : `Exactitud ${p.sentido === 'sube' ? '▲ subiendo' : '▼ bajando'}`}</td>
            <td class="num">${p.consigna} °C</td><td class="num">${l ? nf(l.indicacion) : i === c.actual ? '…' : ''}</td><td class="num">${l ? nf(l.referencia) : ''}</td><td class="num">${l ? `<b>${nfs(l.desviacion)}</b>` : ''}</td><td class="num">${l ? nf(l.dosSigmaRef) : ''}</td></tr>`; }).join('')}
      </tbody></table><div class="sub">La gráfica en vivo está en el banco Temperatura. La pantalla del pozo y la referencia se registran en la sesión.</div></div>`;
    $('#calDetener').onclick = () => dialogo('Detener la calibración', '<div class="sub">Se detiene la calibración; lo medido queda guardado como calibración incompleta.</div>',
      { ok: 'Detener', alAceptar: async () => { POZO.est = await pz('calibracion/detener', { method: 'POST' }); } });
    $('#calConfirmar')?.addEventListener('click', () => pz('calibracion/confirmar', { method: 'POST' }).catch(er => toast(er.message, true)));
  }
  async function cargarLista() {
    const box = $('#calLista'); if (!box) return;
    let lista; try { lista = (await pz('calibracion')).lista; } catch (er) { box.innerHTML = `<div class="aviso mal">${esc(er.message)}</div>`; return; }
    box.innerHTML = lista.length ? `<table><thead><tr><th>Fecha</th><th>Equipo</th><th>Terminación</th><th>Conformidad</th><th>Envío</th><th></th></tr></thead><tbody>
      ${lista.map(x => `<tr><td>${fFecha(x.inicio)}${x.simulada ? ' ' + chip('sim', 'sim.') : ''}</td><td><code>${esc(x.equipo)}</code></td><td>${esc(x.terminacion)}</td>
        <td>${x.conformidad ? chip(x.conformidad === 'conforme' ? 'ok' : 'mal', x.conformidad === 'conforme' ? 'Conforme' : 'No conforme') : '—'}</td>
        <td>${chip(...(EST_CAL_LOCAL[x.estado] || ['info', x.estado]))}${x.error ? `<div class="sub mal-txt">${esc(x.error)}</div>` : ''}</td><td><button class="chico" data-cal="${esc(x.id)}">Informe</button></td></tr>`).join('')}</tbody></table>`
      : '<div class="vacio">Todavía no hay calibraciones del pozo en esta PC.</div>';
    box.querySelectorAll('[data-cal]').forEach(b => b.onclick = () => abrirCalibracion(b.dataset.cal, lista.find(x => x.id === b.dataset.cal)));
  }
  async function abrirCalibracion(id, e) {
    let paq; try { [paq] = await Promise.all([api('/api/temperatura/calibraciones/' + enc(id)), cargarInformeCt()]); } catch (er) { toast(er.message, true); return; }
    const ex = { tecnico: YO?.nombre, estado: paq.simulada ? 'simulada' : e?.estado, hash: e?.hash };
    const vp = paq.verificacion_patron || {}, listo = vp.listo || paq.simulada, enviada = e?.estado === 'recibida';
    dialogo(`Calibración del pozo · ${fDia(paq.inicio)}`, `<div class="aviso ${enviada ? 'ok' : listo ? '' : 'mal'}">${enviada ? `<b>✔ Enviada a TRAZA</b> el ${fFecha(e.recibida)} (huella verificada). El ingeniero la revisa en el Gestor CT.`
        : listo ? 'Revise el informe y envíelo a TRAZA para la aprobación del ingeniero.'
        : `<b>Borrador:</b> ${!vp.registrado ? 'registre el certificado del patrón (sonda de referencia).' : vp.vigente !== true ? 'el certificado del patrón no estaba vigente en la fecha de la calibración.' : 'los coeficientes de la sonda en el 9143 no coinciden con su certificado.'}`}</div>
      <div class="acciones" style="margin:8px 0"><button type="button" id="calPdf">🖨 Imprimir / PDF</button>${enviada ? '' : `<button type="button" class="primario" id="calEnviar" ${listo ? '' : 'disabled'}>Enviar a TRAZA</button>`}</div>
      <div class="informe-ct">${GestorCTInforme.htmlCalibracion(paq, ex)}</div>`, {
      ok: null, ancho: '1000px',
      alAbrir: () => {
        $('#calPdf').onclick = () => GestorCTInforme.imprimirCalibracion(paq, ex);
        $('#calEnviar')?.addEventListener('click', async ev => {
          ev.target.disabled = true; ev.target.textContent = 'Enviando…';
          try { await api(`/api/temperatura/calibraciones/${enc(id)}/enviar`, { method: 'POST' }); toast('✔ Calibración enviada: TRAZA confirmó la huella.'); $('#dlg').close(); cargarLista(); }
          catch (er) { toast(er.message, true); ev.target.disabled = false; ev.target.textContent = 'Enviar a TRAZA'; }
        });
      }
    });
  }
  pintarVivo(); pintarNueva();
  await Promise.all([cargarPatron(), cargarLista()]);
  if (e.conectado && !constantes) leerConstantes();
  let pregunta = '';
  oir(q => {
    if (q !== 'estado') return;
    const c = POZO.est?.calibracion; if (!c) return;
    if (c.pregunta && c.pregunta !== pregunta) toast('Calibración: ' + c.pregunta, true);
    pregunta = c.pregunta || '';
    const k = JSON.stringify([c.activo, c.fase, c.pregunta, c.actual, c.lecturas?.length]);
    if (k === clave) return;
    const termino = clave && JSON.parse(clave)[0] && !c.activo;
    clave = k;
    if (termino) { navegar(); return; }
    pintarVivo();
  });
}

RUTAS.push([/^#\/temperatura\/calibracion$/, vCalibracion]);
