/* TRAZA Estación · banco Temperatura (pozo Fluke 9143, Gestor CT). Fase 5, etapa R2 (2026-12-09).
   Vistas: #/temperatura (pozo, trabajo, prueba en vivo), #/temperatura/ronda/<id>, #/tags/temperatura (lista de tags, bajo «Tags») y #/temperatura/preparar/<tid> (el sensor son los datos del sensor del tag; 28-12-2026).
   La página habla con el portal: /api/pozo/… (agente del pozo), /api/ct/… (Gestor CT) y /api/temperatura/… (trabajo). La prueba la ejecuta
   el agente: cambiar de página, cerrar el navegador o reiniciar el portal NO la interrumpe. */
'use strict';
const enc = encodeURIComponent;
const ct = (ruta, opc) => api('/api/ct/' + ruta, opc);
const pz = (ruta, opc) => api('/api/pozo/' + ruta, opc);
const nn = v => v == null || v === 'NaN' || !isFinite(+v) ? null : +v;   // el agente manda NaN como "NaN"
const MOMENTO = { '': 'Verificación', verificacion: 'Verificación', as_found: 'As-found (como se encontró)', as_left: 'As-left (como se dejó)' };
const TIPO_T = { multipunto: 'Multipunto', punto_unico: 'Punto único', histeresis: 'Histéresis (ida y vuelta)' };
const FASE_B = { inactivo: 'Sin prueba', calentando: 'Llevando a la consigna', estabilizando: 'Esperando la estabilidad del bloque', sensor: 'Esperando al sensor',
  registrando: 'Registrando', terminado: 'Terminada', detenido: 'Detenida', error: 'Interrumpida' };
// Tolerancias IEC 60751 (y la clase «Estándar» de Coopelesca): las mismas del informe y del servidor.
const TOL = { AA: [0.10, 0.0017], A: [0.15, 0.002], B: [0.30, 0.005], C: [0.60, 0.01], 'Estándar': [1.0, 0.015] };
const tolDe = (clase, t) => TOL[clase] ? TOL[clase][0] + TOL[clase][1] * Math.abs(t) : null;

/* ================= Estado en vivo (un solo stream para todas las páginas) ================= */
const POZO = { est: null, muestras: [], avisos: [], conectado: false, fuente: null, oyentes: new Set() };
const MAX_MUESTRAS = 20000;
function conectarStream() {
  if (POZO.fuente) return;
  const f = POZO.fuente = new EventSource('/api/pozo/stream');
  f.addEventListener('estado', ev => { POZO.est = JSON.parse(ev.data); POZO.conectado = true; avisarOyentes('estado'); pintarIndicadorPozo(); });
  f.addEventListener('muestra', ev => {
    const d = JSON.parse(ev.data);
    if (POZO.muestras.length && d.m.t < POZO.muestras.at(-1).t) POZO.muestras = [];   // sesión nueva (cada prueba abre una): el tiempo vuelve a 0
    POZO.muestras.push(d.m); if (POZO.muestras.length > MAX_MUESTRAS) POZO.muestras.splice(0, POZO.muestras.length - MAX_MUESTRAS);
    POZO.ultimaEst = d.est; avisarOyentes('muestra');
  });
  f.addEventListener('aviso', ev => {
    const a = JSON.parse(ev.data); POZO.avisos.unshift(a); POZO.avisos.length = Math.min(POZO.avisos.length, 30);
    if (a.nivel === 'error' || a.nivel === 'warn') toast('Pozo: ' + a.texto, true);
    avisarOyentes('aviso');
  });
  f.addEventListener('cerradas', () => { setTimeout(() => api('/api/temperatura/recoger', { method: 'POST' }).then(r => { if (r.nuevas) { toast(`Prueba de temperatura guardada en «Mis pruebas» (${r.nuevas}).`); refrescarEncabezado(); avisarOyentes('cerradas'); } }).catch(() => { }), 300); });
  f.onerror = () => { POZO.conectado = false; pintarIndicadorPozo(); };   // EventSource reintenta solo
}
const avisarOyentes = q => POZO.oyentes.forEach(o => { try { o(q); } catch (e) { console.error(e); } });
function oir(f) { POZO.oyentes.clear(); POZO.oyentes.add(f); }   // solo la vista actual escucha
addEventListener('hashchange', () => POZO.oyentes.clear());
async function sembrarMuestras() {
  try { const m = await pz('muestras?ultimosS=7200'); if (Array.isArray(m)) POZO.muestras = m; } catch { }
}

/* Indicador en la barra superior y franja de «prueba en curso» visible en todas las páginas. */
function pintarIndicadorPozo() {
  const e = POZO.est, p = $('#puntoPozo'), fr = $('#franjaPozo');
  if (!p) return;
  const b = e?.barrido;
  p.className = 'punto ' + (!POZO.conectado ? 'mal' : b?.activo || e?.calibracion?.activo ? 'ocupado' : e?.conectado ? 'ok' : '');
  $('#estadoPozo').title = !POZO.conectado ? 'Agente del pozo: sin conexión' : b?.activo ? 'Pozo: prueba en curso' : e?.conectado ? `Pozo conectado${e.simulado ? ' (simulador)' : ''}` : 'Pozo desconectado';
  if (fr) {
    fr.hidden = !b?.activo;
    if (b?.activo) fr.innerHTML = `<span class="punto ocupado"></span><b>Prueba de temperatura en curso</b> · ${esc(b.trabajo?.tag || 'prueba libre')} · punto ${b.actual + 1} de ${b.puntos.length}
      (${esc(b.puntos[b.actual] ?? '')} °C) · ${esc(FASE_B[b.fase] || b.fase)}${b.pregunta ? ' · <b>⚠ no se estabiliza</b>' : ''}<span style="flex:1"></span><span>Ver la prueba →</span>`;
  }
}

/* ================= Gráfica en vivo (canvas, sin librerías) ================= */
function colores() {
  const cs = getComputedStyle(document.documentElement), v = n => cs.getPropertyValue(n).trim();
  return { tinta: v('--tinta-2'), linea: v('--linea'), bloque: v('--acento'), consigna: v('--tinta-3'), ref: v('--baja'), uut: v('--alta'), estable: v('--bien'), err: v('--critica') };
}
function dibujar(cv, series, { yUnidad = '°C', banda = null, minRango = 0.5 } = {}) {
  const dpr = devicePixelRatio || 1, W = cv.clientWidth, H = cv.clientHeight;
  if (!W || !H) return;
  if (cv.width !== W * dpr || cv.height !== H * dpr) { cv.width = W * dpr; cv.height = H * dpr; }
  const g = cv.getContext('2d'); g.setTransform(dpr, 0, 0, dpr, 0, 0); g.clearRect(0, 0, W, H);
  const c = colores(), L = 56, R = 12, T = 10, B = 26, w = W - L - R, h = H - T - B;
  const pts = series.flatMap(s => s.datos);
  if (!pts.length) { g.fillStyle = c.tinta; g.font = '13px Segoe UI'; g.fillText('Sin datos todavía.', L + 10, T + 24); return; }
  let x0 = Math.min(...pts.map(p => p[0])), x1 = Math.max(...pts.map(p => p[0]));
  let y0 = Math.min(...pts.map(p => p[1])), y1 = Math.max(...pts.map(p => p[1]));
  if (x1 - x0 < 60) x1 = x0 + 60;
  if (y1 - y0 < minRango) { const m = (y0 + y1) / 2; y0 = m - minRango / 2; y1 = m + minRango / 2; }
  const pad = (y1 - y0) * 0.08; y0 -= pad; y1 += pad;
  const X = t => L + (t - x0) / (x1 - x0) * w, Y = v => T + h - (v - y0) / (y1 - y0) * h;
  // rejilla y ejes
  g.strokeStyle = c.linea; g.fillStyle = c.tinta; g.lineWidth = 1; g.font = '11px Segoe UI';
  const paso = (a, b, n) => { const r = (b - a) / n, p = Math.pow(10, Math.floor(Math.log10(r))); return [1, 2, 2.5, 5, 10].map(k => k * p).find(k => k >= r) || 10 * p; };
  const py = paso(y0, y1, 5), dec = Math.max(0, -Math.floor(Math.log10(py)) + (py.toString().includes('.5') ? 1 : 0));
  for (let v = Math.ceil(y0 / py) * py; v <= y1; v += py) { const y = Y(v); g.beginPath(); g.moveTo(L, y); g.lineTo(W - R, y); g.stroke(); g.fillText(v.toFixed(dec), 4, y + 4); }
  const px = paso(x0, x1, 6) < 60 ? 60 : Math.ceil(paso(x0, x1, 6) / 60) * 60;
  for (let t = Math.ceil(x0 / px) * px; t <= x1; t += px) { const x = X(t); g.beginPath(); g.moveTo(x, T); g.lineTo(x, T + h); g.stroke(); const m = Math.round((t - x1) / 60); g.fillText(m === 0 ? 'ahora' : `${m} min`, x - 14, H - 8); }
  g.fillText(yUnidad, 4, T + 10);
  if (banda) { g.fillStyle = banda.color; g.globalAlpha = 0.12; g.fillRect(L, Y(banda.hasta), w, Y(banda.desde) - Y(banda.hasta)); g.globalAlpha = 1; }
  for (const s of series) {
    if (!s.datos.length) continue;
    g.strokeStyle = s.color; g.lineWidth = s.ancho || 1.6; g.setLineDash(s.guion ? [6, 4] : []); g.beginPath();
    let antes = null;
    for (const [t, v] of s.datos) { const x = X(t), y = Y(v); if (antes == null || t - antes > 30) g.moveTo(x, y); else g.lineTo(x, y); antes = t; }
    g.stroke();
  }
  g.setLineDash([]);
}

/* ================= Página principal del banco ================= */
async function vTemperatura(v) {
  conectarStream();
  const [est, puertos, sim, mis, recol] = await Promise.all([pz('estado').catch(e => ({ errorAgente: e.message })), pz('puertos').catch(() => []), pz('simulador').catch(() => null),
    ct('mis-rondas').catch(() => ({ en_curso: [], proximas: [] })), api('/api/temperatura/recolector').catch(() => ({}))]);
  if (est.errorAgente) {
    v.innerHTML = `<div class="panel"><h2>Banco Temperatura · Fluke 9143</h2><div class="aviso mal">${esc(est.errorAgente)}</div>
      <div class="sub">El agente del pozo es un programa aparte (<code>TrazaEstacion\\AgentePozo</code>). Si se reinicia, una prueba en curso no se pierde.</div></div>`;
    return;
  }
  POZO.est = est; await sembrarMuestras();
  const avanzado = localStorage.getItem('traza-pozo-avanzado') === '1';
  v.innerHTML = `
    <div class="panel"><div class="cabecera"><h2>Banco Temperatura · Fluke 9143</h2>
      <div class="fila"><button onclick="irRondaEnCurso('temperatura')" title="Abre su ronda en curso (Mis pruebas, pestaña Temperatura)">Seleccionar tag…</button><a class="boton" href="#/temperatura/calibracion">Calibración del pozo</a><label style="color:inherit;font-size:13px"><input type="checkbox" id="tAvanzado" ${avanzado ? 'checked' : ''}> Modo avanzado</label></div></div>
      <div class="sub">Flujo: <b>1</b> preparar el tag (ficha con fotos) → <b>2</b> conectar el pozo → <b>3</b> configurar e iniciar → <b>4</b> la prueba corre sola → <b>5</b> revisar y enviar en «Mis pruebas».
      La prueba la ejecuta el agente del pozo: puede cambiar de página o trabajar en el banco Presión mientras tanto.</div>
      ${recol.error ? `<div class="aviso mal">Bandeja del agente: ${esc(recol.error)}</div>` : ''}</div>
    <div class="rejilla-temp">
      <div class="panel" id="tPozo"></div>
      <div class="panel" id="tTrabajo"></div>
    </div>
    <div class="panel" id="tPrueba"></div>
    <div class="panel" id="tVivo">
      <div class="cabecera"><h3 style="margin:0">Temperatura en tiempo real</h3>
        <div class="fila"><label>Ventana <select id="tVentana">${[[300, '5 min'], [900, '15 min'], [1800, '30 min'], [3600, '1 h'], [7200, '2 h'], [0, 'Todo']].map(([s, n]) => `<option value="${s}" ${s === 900 ? 'selected' : ''}>${n}</option>`).join('')}</select></label></div></div>
      <div class="kpis" id="tKpis"></div>
      <div class="leyenda-t"><span><i style="background:var(--acento)"></i>Bloque</span><span><i class="guion"></i>Consigna</span><span><i style="background:var(--baja)"></i>Referencia CH1</span><span><i style="background:var(--alta)"></i>Sensor CH2</span></div>
      <canvas id="gTemp" class="grafica-t"></canvas>
      <div class="sub" style="margin-top:4px">Error del sensor (CH2 − CH1), °C</div>
      <canvas id="gErr" class="grafica-t chica"></canvas>
    </div>
    <div class="panel" id="tGradas"></div>
    <div class="panel" id="tRondas"></div>`;
  $('#tAvanzado').onchange = e => { localStorage.setItem('traza-pozo-avanzado', e.target.checked ? '1' : '0'); pintarPozo(); };
  $('#tVentana').onchange = () => pintarGraficas();
  let claveP = '', claveT = '';
  function pintarPozo() {
    const e = POZO.est, a = e.ajustes || {}, av = $('#tAvanzado').checked, b = e.barrido, ocup = b.activo || e.calibracion?.activo;
    $('#tPozo').innerHTML = `<h3 style="margin-top:0">2. Pozo</h3>
      ${!POZO.conectado ? '<div class="aviso mal">Sin conexión con el agente del pozo (se reintenta solo).</div>' : ''}
      ${e.conectado ? `<div class="aviso ${e.simulado ? '' : 'ok'}"><b>Conectado</b> · ${esc(e.idn)}${e.simulado ? ' · <b>SIMULADOR</b> (la prueba queda como práctica)' : ` · ${esc(a.puerto)}`}</div>`
        : '<div class="aviso">Desconectado. Conecte el pozo para probar.</div>'}
      ${e.ultimoError ? `<div class="sub mal-txt">${esc(e.ultimoError)}</div>` : ''}
      <div class="fila" style="margin-top:8px">
        ${e.conectado ? `<button id="tDesc" ${ocup ? 'disabled title="Hay una prueba en curso"' : ''}>Desconectar</button>`
          : `<select id="tPuerto" style="max-width:120px">${['auto', ...puertos.filter(p => p !== 'auto')].map(p => `<option value="${esc(p)}" ${p === (a.puerto || 'auto') ? 'selected' : ''}>${p === 'auto' ? 'Automático' : esc(p)}</option>`).join('')}</select>
             ${av ? `<select id="tFuente" style="max-width:220px"><option value="equipo">Equipo 9143 · RS-232</option><option value="sim" ${a.simulado ? 'selected' : ''}>Simulador (práctica)</option></select>` : ''}
             <button class="primario" id="tCon">Conectar</button>`}
      </div>
      ${e.conectado && !ocup ? `<div class="fila" style="margin-top:10px"><label>Consigna (°C)</label><input type="number" id="tSp" step="0.1" style="width:100px" value="${nn(e.ultima?.consigna) ?? ''}">
        <button id="tSpOk">Aplicar</button><button id="tCalor">${e.ultima?.calentando ? 'Apagar calentamiento' : 'Encender calentamiento'}</button></div>
        <div class="sub">Límites de consigna: ${a.consignaMinC} a ${a.consignaMaxC} °C.</div>` : ''}
      ${av && e.conectado && e.simulado && sim ? `<div class="fila" style="margin-top:10px"><label>Escenario</label><select id="tEsc">${['real', 'ideal', 'claseA', 'claseB', 'fuera', 'pozo'].map(p => `<option ${p === sim.preset ? 'selected' : ''}>${p}</option>`).join('')}</select>
        <label>Aceleración ×</label><input type="number" id="tAcel" min="1" max="60" value="${sim.aceleracion}" style="width:70px"><button id="tSimOk" ${ocup ? 'disabled' : ''}>Aplicar</button></div>` : ''}
      ${POZO.avisos.length ? `<details style="margin-top:8px"><summary class="sub">Eventos del pozo (${POZO.avisos.length})</summary><div class="sub">${POZO.avisos.slice(0, 12).map(x => `<div class="${x.nivel === 'error' ? 'mal-txt' : ''}">${fFecha(x.hora).slice(-5)} · ${esc(x.texto)}</div>`).join('')}</div></details>` : ''}`;
    const accion = async (f, ok) => { try { const r = await f(); if (r?.conectado !== undefined) POZO.est = r; if (ok) toast(ok); pintarTodo(true); } catch (er) { toast(er.message, true); } };
    $('#tCon')?.addEventListener('click', () => accion(() => pz('conectar', { json: { ...a, puerto: $('#tPuerto').value, simulado: $('#tFuente') ? $('#tFuente').value === 'sim' : false } }), 'Pozo conectado.'));
    $('#tDesc')?.addEventListener('click', () => accion(() => pz('desconectar', { method: 'POST' }), 'Pozo desconectado.'));
    $('#tSpOk')?.addEventListener('click', () => accion(() => pz('consigna', { json: { valor: num($('#tSp').value) } }), 'Consigna aplicada.'));
    $('#tCalor')?.addEventListener('click', () => accion(() => pz('calentamiento', { json: { encendido: !e.ultima?.calentando } })));
    $('#tSimOk')?.addEventListener('click', () => accion(() => pz(`simulador?preset=${enc($('#tEsc').value)}`, { json: { ...sim, aceleracion: num($('#tAcel').value) } }).then(s => { Object.assign(sim, s); return null; }), 'Simulador actualizado.'));
  }
  function pintarTrabajo() {
    const t = POZO.est.trabajo, b = POZO.est.barrido;
    $('#tTrabajo').innerHTML = `<h3 style="margin-top:0">1. Tag y sensor</h3>` + (t ? `
      <dl class="datos"><dt>${t.libre ? 'Prueba libre' : 'Tag'}</dt><dd>${t.libre ? `<b>${esc(t.tag || '')}</b> · ${esc(t.descripcion || '')}<div class="sub">Sensor sin tag: la prueba queda en esta PC hasta asociarla a un tag (Mis pruebas).</div>` : `<b>${esc(t.tag)}</b> · ${esc(t.tid)}<div class="sub">${esc(t.central || '')} · ${esc(t.descripcion || '')}</div>`}</dd>
        <dt>Sensor</dt><dd>${esc(t.perfil.nombre)}${t.perfil.serie ? ' · S/N ' + esc(t.perfil.serie) : ' · sin serie'}<div class="sub">Pt${t.perfil.r0} · ${t.perfil.hilos} hilos · clase ${esc(t.perfil.claseObjetivo)}${t.perfil.rCableOhm ? ` · cable ${t.perfil.rCableOhm} Ω` : ''}${POZO.est.correccionCh2Ohm > 0 ? ` · corrección del 9143 −${nf(POZO.est.correccionCh2Ohm, 2)} Ω` : ''}</div></dd>
        <dt>Momento</dt><dd>${esc(MOMENTO[t.momento || ''])}</dd>
        <dt>Ronda</dt><dd>${t.libre ? '—' : t.fueraRonda ? 'Fuera de ronda: ' + esc(t.motivoFueraRonda) : esc(t.ronda || '—')}</dd>
        <dt>Ficha</dt><dd>${esc(t.ficha?.observaciones || '')}<div class="fotos" style="margin-top:6px">${(t.ficha?.fotos || []).map(f => `<a href="/api/pozo/trabajo/fotos/${f.n}" target="_blank"><img src="/api/pozo/trabajo/fotos/${f.n}" alt="Foto ${f.n}"></a>`).join('')}</div></dd></dl>
      ${b.activo ? '' : '<div class="acciones"><button id="tQuitar">Quitar el trabajo</button></div>'}`
      : `<div class="aviso">No hay tag preparado. Elija uno de su ronda (abajo) o use «Seleccionar tag…». La ficha del sensor es obligatoria antes de probar.</div>`);
    $('#tQuitar')?.addEventListener('click', async () => { try { POZO.est = await pz('trabajo/quitar', { method: 'POST' }); pintarTodo(true); } catch (er) { toast(er.message, true); } });
  }
  function pintarPrueba() {
    const e = POZO.est, b = e.barrido;
    if (b.activo) {
      const r = b.resultados.length, ahora = Date.now(), ini = b.inicio ? new Date(b.inicio).getTime() : ahora;
      $('#tPrueba').innerHTML = `<div class="cabecera"><h3 style="margin:0">3. Prueba en curso · ${esc(b.trabajo?.tag || 'prueba libre')}</h3><button class="peligro" id="tDetener">Detener la prueba</button></div>
        ${b.pregunta ? `<div class="aviso mal">⚠ ${esc(b.pregunta)}</div>` : ''}
        <div class="pasos-t">${b.puntos.map((p, i) => `<span class="paso-t ${i < r ? 'hecho' : i === b.actual ? 'actual' : ''}">${i + 1}<small>${p} °C</small></span>`).join('')}</div>
        <div class="aviso info"><b>${esc(FASE_B[b.fase] || b.fase)}</b> · ${esc(b.mensaje || '')}</div>
        <div class="sub">Iniciada ${fFecha(b.inicio)} · ${Math.round((ahora - ini) / 60000)} min · ${r} de ${b.puntos.length} puntos registrados.
          Detenerla la deja guardada como <b>descartada</b> (no se envía).</div>`;
      $('#tDetener').onclick = () => dialogo('Detener la prueba', '<div class="sub">La prueba se corta ahora. Lo medido queda guardado en «Mis pruebas» como descartada (detenida por el técnico) y TRAZA recibe el aviso.</div>',
        { ok: 'Detener', alAceptar: async () => { POZO.est = await pz('barrido/detener', { method: 'POST' }); pintarTodo(true); } });
      return;
    }
    const c = { modo: 'lineal', inicio: 50, fin: 100, paso: 25, lista: '', registroS: 120, idaYVuelta: false, criterio: 'ambos', esperarSensor: true, timeoutMin: 30, alTerminar: 'mantener', consignaFinal: 30,
      ...JSON.parse(localStorage.getItem('traza-pozo-config') || '{}') };
    const a = e.ajustes || {}, listo = e.conectado && e.trabajo;
    $('#tPrueba').innerHTML = `<h3 style="margin-top:0">3. Configurar e iniciar</h3>
      ${b.fase === 'terminado' || b.fase === 'detenido' || b.fase === 'error' ? `<div class="aviso ${b.fase === 'terminado' ? 'ok' : 'mal'}">Última prueba: <b>${esc(FASE_B[b.fase])}</b> · ${esc(b.mensaje || '')}. Revísela en <a href="#/pruebas">Mis pruebas</a>.</div>` : ''}
      <form id="fCfg" class="campos-t">
        <label>Modo<select name="modo"><option value="lineal" ${c.modo === 'lineal' ? 'selected' : ''}>Escalones lineales</option><option value="lista" ${c.modo === 'lista' ? 'selected' : ''}>Lista de puntos (1 punto = punto único)</option></select></label>
        <span class="lineal"><label>Inicio (°C)<input name="inicio" type="number" step="0.1" value="${c.inicio}"></label><label>Fin (°C)<input name="fin" type="number" step="0.1" value="${c.fin}"></label><label>Paso (°C)<input name="paso" type="number" step="0.1" min="0.1" value="${c.paso}"></label></span>
        <label class="lista">Puntos (°C, separados por ;)<input name="lista" type="text" value="${esc(c.lista)}" placeholder="50; 75; 100"></label>
        <label>Registro estable (s)<input name="registroS" type="number" min="10" max="3600" value="${c.registroS}"></label>
        <label style="color:inherit"><input type="checkbox" name="idaYVuelta" ${c.idaYVuelta ? 'checked' : ''}> Ida y vuelta (histéresis)</label>
        <details class="mas-t"><summary>Más opciones</summary>
          <div class="campos-t">
            <label>Criterio del bloque<select name="criterio">${[['ambos', 'Equipo y criterio propio'], ['equipo', 'Indicador del equipo'], ['propio', 'Criterio propio (p-p)']].map(([k, n]) => `<option value="${k}" ${c.criterio === k ? 'selected' : ''}>${n}</option>`).join('')}</select></label>
            <label>Bloque p-p ≤ (°C)<input name="criterioEstabilidadC" type="number" step="0.001" min="0.001" max="5" value="${a.criterioEstabilidadC}"></label>
            <label>Durante (s)<input name="tiempoEstableS" type="number" min="5" max="3600" value="${a.tiempoEstableS}"></label>
            <label style="color:inherit"><input type="checkbox" name="esperarSensor" ${c.esperarSensor ? 'checked' : ''}> Esperar también al sensor</label>
            <label>Error estable ± (°C)<input name="criterioSensorC" type="number" step="0.001" min="0.001" max="5" value="${a.criterioSensorC}"></label>
            <label>Aviso si no estabiliza (min)<input name="timeoutMin" type="number" min="1" max="240" value="${c.timeoutMin}"></label>
            <label>Al terminar<select name="alTerminar">${[['mantener', 'Mantener la última consigna'], ['apagar', 'Apagar el calentamiento'], ['consigna', 'Ir a una consigna final']].map(([k, n]) => `<option value="${k}" ${c.alTerminar === k ? 'selected' : ''}>${n}</option>`).join('')}</select></label>
            <label>Consigna final (°C)<input name="consignaFinal" type="number" step="0.1" value="${c.consignaFinal}"></label>
          </div></details>
        <div class="msg-error" id="cfgErr"></div>
        <div class="acciones"><span class="sub" id="cfgRes"></span><button class="primario" ${listo ? '' : 'disabled'} title="${listo ? '' : 'Falta preparar el tag o conectar el pozo'}">Iniciar prueba</button></div>
      </form>`;
    const f = $('#fCfg');
    const resumen = () => {
      f.querySelector('.lineal').hidden = f.modo.value !== 'lineal'; f.querySelector('.lista').hidden = f.modo.value !== 'lista';
      let p = [];
      if (f.modo.value === 'lineal') { const i = num(f.inicio.value), fi = num(f.fin.value), s = Math.abs(num(f.paso.value)); if (s > 0) for (let x = i; fi >= i ? x <= fi + 1e-9 : x >= fi - 1e-9; x += fi >= i ? s : -s) p.push(+x.toFixed(2)); }
      else p = f.lista.value.split(/[;\s]+/).map(num).filter(x => x != null && !isNaN(x));
      if (f.idaYVuelta.checked && p.length > 1) p = p.concat(p.slice(0, -1).reverse());
      $('#cfgRes').textContent = p.length ? `${p.length} punto(s): ${p.join(' → ')} °C` : '';
    };
    f.oninput = resumen; resumen();
    f.onsubmit = async ev => {
      ev.preventDefault(); $('#cfgErr').textContent = '';
      const cfg = { modo: f.modo.value, inicio: num(f.inicio.value), fin: num(f.fin.value), paso: num(f.paso.value), lista: f.lista.value, registroS: num(f.registroS.value),
        idaYVuelta: f.idaYVuelta.checked, criterio: f.criterio.value, esperarSensor: f.esperarSensor.checked, timeoutMin: num(f.timeoutMin.value), alTerminar: f.alTerminar.value, consignaFinal: num(f.consignaFinal.value) };
      try {
        const nuevos = { ...a, criterioEstabilidadC: num(f.criterioEstabilidadC.value), tiempoEstableS: num(f.tiempoEstableS.value), criterioSensorC: num(f.criterioSensorC.value) };
        if (nuevos.criterioEstabilidadC !== a.criterioEstabilidadC || nuevos.tiempoEstableS !== a.tiempoEstableS || nuevos.criterioSensorC !== a.criterioSensorC) await pz('ajustes', { json: nuevos });
        POZO.est = await pz('barrido/iniciar', { json: cfg });
        localStorage.setItem('traza-pozo-config', JSON.stringify(cfg));
        toast('Prueba iniciada.'); pintarTodo(true);
      } catch (er) { $('#cfgErr').textContent = er.message; }
    };
  }
  function pintarKpis() {
    const m = POZO.muestras.at(-1), t = POZO.est.trabajo, clase = t?.perfil?.claseObjetivo;
    const err = m && nn(m.uut) != null && nn(m.ref) != null ? m.uut - m.ref : null, tol = err != null ? tolDe(clase, m.ref) : null;
    const k = (n, v, sub = '') => `<div class="kpi-t"><span>${n}</span><b>${v}</b>${sub ? `<small>${sub}</small>` : ''}</div>`;
    $('#tKpis').innerHTML = k('Bloque', fNum(nn(m?.temp), 3) + ' °C', m?.estableEquipo ? '<span class="ok-txt">estable (equipo)</span>' : '') + k('Consigna', fNum(nn(m?.consigna), 2) + ' °C', m?.calentando ? 'calentamiento encendido' : 'calentamiento apagado')
      + k('Referencia CH1', fNum(nn(m?.ref), 3) + ' °C') + k('Sensor CH2', fNum(nn(m?.uut), 3) + ' °C', nn(m?.rUut) != null ? fNum(m.rUut, 3) + ' Ω' : '')
      + k('Error CH2 − CH1', fSig(err, 3) + ' °C', tol != null ? `tolerancia clase ${esc(clase)}: ± ${fNum(tol, 3)}` : '');
  }
  function pintarGraficas() {
    const ven = +$('#tVentana').value, ms = POZO.muestras, tf = ms.at(-1)?.t ?? 0, desde = ven ? tf - ven : -Infinity;
    const w = ms.filter(m => m.t >= desde), s = (campo) => w.filter(m => nn(m[campo]) != null).map(m => [m.t, +m[campo]]);
    const c = colores();
    dibujar($('#gTemp'), [{ datos: s('consigna'), color: c.consigna, guion: true, ancho: 1.2 }, { datos: s('temp'), color: c.bloque, ancho: 2 }, { datos: s('ref'), color: c.ref }, { datos: s('uut'), color: c.uut }]);
    const err = w.filter(m => nn(m.uut) != null && nn(m.ref) != null).map(m => [m.t, m.uut - m.ref]);
    const ult = w.at(-1), tol = ult && nn(ult.ref) != null ? tolDe(POZO.est.trabajo?.perfil?.claseObjetivo, ult.ref) : null;
    dibujar($('#gErr'), [{ datos: err, color: c.err, ancho: 1.6 }], { minRango: tol ? tol * 2.4 : 0.2, banda: tol ? { desde: -tol, hasta: tol, color: c.estable } : null });
  }
  function pintarGradas() {
    const b = POZO.est.barrido, clase = (b.sensor || POZO.est.trabajo?.perfil)?.claseObjetivo;
    const filas = b.resultados || [];
    $('#tGradas').innerHTML = `<h3 style="margin-top:0">Gradas registradas ${b.activo ? '' : '(última prueba)'}</h3>` + (filas.length ? `<table><thead><tr><th>N.º</th><th class="num">Consigna</th><th class="num">Bloque</th><th class="num">Referencia</th><th class="num">Sensor</th><th class="num">Error</th><th class="num">U (k=2)</th><th class="num">Tolerancia</th><th></th></tr></thead><tbody>
      ${filas.map(r => { const s = r.est.sensor, tol = s ? tolDe(clase, s.mediaRef) : null, ok = s && tol != null ? Math.abs(s.error) <= tol : null;
        return `<tr><td>${r.indice}</td><td class="num">${fNum(r.consigna, 2)}</td><td class="num">${fNum(nn(r.est.media), 3)}</td><td class="num">${fNum(nn(s?.mediaRef), 3)}</td><td class="num">${fNum(nn(s?.mediaUut), 3)}</td>
          <td class="num">${fSig(nn(s?.error), 3)}</td><td class="num">${fNum(nn(s?.uExpandida), 3)}</td><td class="num">${tol != null ? '± ' + fNum(tol, 3) : '—'}</td><td>${ok == null ? '' : ok ? '<span class="ok-txt">✓</span>' : '<span class="mal-txt">✗</span>'}</td></tr>`; }).join('')}</tbody></table>
      <div class="sub">Cálculo en vivo del agente. El veredicto oficial lo da TRAZA al aprobar.</div>` : '<div class="vacio">Todavía no hay gradas registradas.</div>');
  }
  async function pintarRondas() {
    const rs = [...mis.en_curso, ...mis.proximas];
    $('#tRondas').innerHTML = `<h3 style="margin-top:0">Mis rondas de temperatura (Gestor CT)</h3>` + (rs.length ? `<div class="rejilla">${rs.map(r => `<div class="tarjeta" onclick="irA(rutaRonda(${r.id}, 'temperatura'))">
        <div class="t-cab"><h3>${esc(r.nombre)}</h3>${chip(r.estado === 'en_curso' ? 'aviso' : 'info', r.estado === 'en_curso' ? 'En curso' : 'Programada')}</div>
        <div class="sub">${esc(r.central)} · ${fDia(r.inicio)} al ${fDia(r.fin)}${r.tipo === 'puntual' ? ' · puntual' : ''}</div>
        <div class="t-pie"><div class="barra-av"><span style="width:${r.tags_total ? Math.round(100 * r.tags_probados / r.tags_total) : 0}%"></span></div>
        <div class="sub">Temperatura: ${r.tags_probados} de ${r.tags_total} tags probados · ${r.tags_aprobados} aprobados</div></div></div>`).join('')}</div>`
      : '<div class="vacio">No tiene rondas de temperatura en curso. Para probar un tag use «Seleccionar tag…».</div>');
  }
  function pintarTodo(forzar = false) {
    const e = POZO.est, b = e.barrido;
    const kp = [e.conectado, e.simulado, e.idn, e.ultimoError, b.activo, e.calibracion?.activo, e.ultima?.calentando, POZO.conectado, POZO.avisos.length].join('|');
    if (forzar || kp !== claveP) { claveP = kp; pintarPozo(); pintarTrabajo(); }
    const kt = [b.activo, b.fase, b.actual, b.mensaje, b.pregunta, b.resultados.length, !!e.trabajo, e.conectado].join('|');
    if (forzar || kt !== claveT) { claveT = kt; pintarPrueba(); pintarGradas(); }
  }
  pintarTodo(true); pintarRondas(); pintarKpis(); pintarGraficas();
  let raf = 0;
  oir(q => {
    if (q === 'muestra') { if (!raf) raf = requestAnimationFrame(() => { raf = 0; pintarKpis(); pintarGraficas(); }); }
    else if (q === 'estado' || q === 'aviso') pintarTodo();
  });
}

/* ================= Ronda de temperatura (Gestor CT) ================= */
async function vTempRonda(v, id) {
  const [rondas, reg] = await Promise.all([ct('rondas?cerradas=true'), api('/api/registro')]);
  localStorage.setItem('traza-banco', 'temperatura');
  const r = rondas.find(x => String(x.id) === id); if (!r) throw new Error('No existe esa ronda de temperatura.');
  const [ts, ps] = await Promise.all([ct('tags?central=' + enc(r.central)), ct(`pruebas?central=${enc(r.central)}&simuladas=true&limite=2000`)]);
  // Estado de cada tag en la ronda: el mismo criterio que la Estación anterior (la prueba más reciente de la ronda, del servidor o de esta PC).
  const practica = !!YO_CT?.aprobar_simuladas, ult = new Map(), prac = new Map();
  // 10-12-2026: una prueba de práctica (pozo simulado) no cuenta para la ronda, pero se muestra para que el técnico sepa que la hizo.
  const anotarPrac = (tid, inicio) => { const t = new Date(inicio).getTime(), a = prac.get(tid); if (!a || t > a) prac.set(tid, t); };
  const anotar = (tid, estado, inicio) => { const t = new Date(inicio).getTime(), a = ult.get(tid); if (!a || t > a.t) ult.set(tid, { estado, t }); };
  for (const p of ps) if (p.ronda_id === r.id && p.tid && p.simulada && !practica) anotarPrac(p.tid, p.inicio);
  for (const p of ps) if (p.ronda_id === r.id && p.tid && !(p.simulada && !practica)) anotar(p.tid, p.estado === 'aprobada' ? 'aprobada' : p.estado === 'rechazada' ? 'rechazada' : 'por_aprobar', p.inicio);
  const desde = new Date(r.inicio + 'T00:00:00').getTime(), hasta = new Date(r.fin + 'T23:59:59').getTime();
  for (const e of reg.filter(e => e.banco === 'temperatura')) {
    const t = new Date(e.inicio).getTime();
    if (e.tid && ['sin_enviar', 'pendiente', 'enviando'].includes(e.estado) && !(e.simulada && !practica) && t >= desde && t <= hasta) anotar(e.tid, 'sin_enviar', e.inicio);
    else if (e.tid && e.simulada && !practica && e.estado !== 'descartada' && t >= desde && t <= hasta) anotarPrac(e.tid, e.inicio);
  }
  // Mismo criterio que TRAZA (RondaPedido.SqlTagEnRonda) para contar y asignar la ronda: agregado a mano o de la ronda puntual = sí;
  // ronda completa = tags de sus unidades (una de unidad no lleva los comunes) que no se quitaron a mano (15-12-2026).
  const enR = t => (r.tags || []).includes(t.tid) || (r.tipo !== 'puntual' && !(r.excluidos || []).includes(t.tid) && (!r.unidad_gen || String(r.unidad_gen).split(',').includes(t.unidad_gen)));
  const tags = ts.filter(t => t.estado_cal !== 'no_aplica' && enR(t));
  const EST = { aprobada: ['aprobada', 'Aprobada'], por_aprobar: ['por_aprobar', 'Realizada · por aprobar'], sin_enviar: ['aviso', 'Realizada · sin enviar'], rechazada: ['rechazada', 'Rechazada · repetir'] };
  const ug = [...new Set(tags.map(t => t.unidad_gen || 'Comunes'))].sort();
  const hechos = tags.filter(t => ['aprobada', 'por_aprobar', 'sin_enviar'].includes(ult.get(t.tid)?.estado)).length, aprob = tags.filter(t => ult.get(t.tid)?.estado === 'aprobada').length;
  let filtro = '', unidad = '';
  const pintar = () => {
    const q = filtro.toLowerCase().split(/\s+/).filter(Boolean);
    const l = tags.filter(t => (!unidad || (t.unidad_gen || 'Comunes') === unidad) && q.every(w => `${t.tid} ${t.tag} ${t.descripcion || ''} ${t.sensor_serie || ''}`.toLowerCase().includes(w)));
    $('#tagsRondaT').innerHTML = l.length ? l.map(t => { const u = ult.get(t.tid)?.estado; return `<tr><td><a href="#/tags/temperatura/${enc(t.tid)}"><b>${esc(t.tag)}</b></a><div class="sub">${esc(t.tid)} · ${esc(t.descripcion || '')}</div></td>
      <td>${t.con_sensor ? esc([t.sensor_fabricante, t.sensor_modelo].filter(Boolean).join(' ') || t.sensor_elemento || 'Sin marca ni modelo') + `<div class="sub">${t.sensor_serie ? 'S/N ' + esc(t.sensor_serie) : 'sin serie'} · clase ${esc(t.sensor_clase || '—')}</div>` : '<span class="sub">Sin sensor</span>'}</td>
      <td>${u ? chip(...EST[u]) : chip('info', 'Pendiente')}${!u && prac.has(t.tid) ? `<div class="sub">${chip('sim', 'Práctica')} ${fDia(new Date(prac.get(t.tid)).toISOString())} · no cuenta: el pozo estaba simulado</div>` : ''}</td><td>${t.vence ? fDia(t.vence) : '—'}</td>
      <td style="text-align:right">${r.estado !== 'cerrada' ? `<button class="${!u || u === 'rechazada' ? 'primario' : ''}" onclick="irA('#/temperatura/preparar/${enc(t.tid)}')">Preparar</button>` : ''}</td></tr>`; }).join('')
      : '<tr><td colspan="5" class="vacio">Ningún tag coincide.</td></tr>';
  };
  v.innerHTML = `<div class="panel"><div class="cabecera"><div><h2>Ronda ${esc(r.nombre)} · temperatura</h2><div class="sub">${esc(r.central)}${r.unidad_gen ? ' ' + esc(String(r.unidad_gen).split(',').join(' + ')) : ''} · ${fDia(r.inicio)} al ${fDia(r.fin)} · ${r.tipo === 'puntual' ? 'puntual' : 'completa'} · técnicos: ${r.tecnicos?.length ? esc(r.tecnicos.join(', ')) : 'todos'}</div></div>
      <div class="fila">${pestRonda('temperatura', r.id)}${chipRonda(r)}${volver('#/pruebas', 'Mis pruebas')}</div></div>
      ${r.estado === 'cerrada' ? '<div class="aviso info">Ronda cerrada: queda para consulta.</div>' : ''}
      <div class="barra-av"><span style="width:${tags.length ? Math.round(100 * hechos / tags.length) : 0}%"></span></div>
      <div class="sub">${hechos} de ${tags.length} realizadas · ${aprob} aprobadas</div>
      <div class="fila" style="margin-top:12px"><div class="fila" id="pestUT">${['', ...ug].map(u => `<button class="chico ${u === '' ? 'primario' : ''}" data-u="${esc(u)}">${esc(u || 'Todas')}</button>`).join('')}</div>
        <input type="search" id="buscaRT" placeholder="Buscar tag, descripción, TG- o serie…" style="max-width:340px"></div></div>
    <div class="panel tabla"><table><thead><tr><th>Tag</th><th>Sensor</th><th>En esta ronda</th><th>Vence</th><th></th></tr></thead><tbody id="tagsRondaT"></tbody></table></div>
    <div id="pruebasRondaT"></div>`;
  panelPruebas($('#pruebasRondaT'), reg.filter(e => e.banco === 'temperatura' && deRonda(e, r)), 'Mis pruebas de temperatura en esta ronda', reg);
  $('#buscaRT').oninput = e => { filtro = e.target.value; pintar(); };
  $('#buscaRT').onkeydown = e => { if (e.key === 'Escape') { e.target.value = ''; filtro = ''; pintar(); } };
  $('#pestUT').onclick = e => { const b = e.target.closest('button'); if (!b) return; unidad = b.dataset.u; $('#pestUT').querySelectorAll('button').forEach(x => x.classList.toggle('primario', x === b)); pintar(); };
  pintar();
}

/* ================= Tags de temperatura (cualquier tag; fuera de ronda pide motivo) ================= */
async function vTempTags(v) {
  const centrales = await ct('centrales').catch(() => []);
  v.innerHTML = `<div class="panel"><div class="cabecera"><h2>Tags de temperatura (Gestor CT)</h2><div class="fila">${pestBanco('temperatura', '#/tags', '#/tags/temperatura')}</div></div>
    <div class="fila"><select id="tcCentral" style="max-width:200px"><option value="">Todas las centrales</option>${centrales.map(c => `<option>${esc(c.central ?? c)}</option>`).join('')}</select>
    <input type="search" id="tcBuscar" placeholder="Buscar tag, descripción, TG- o serie…" style="max-width:360px"></div>
    <div class="sub" style="margin-top:6px">Si el tag no está en una de sus rondas en curso, la prueba queda «fuera de ronda» y pide el motivo.</div></div>
    <div class="panel tabla"><table><thead><tr><th>Tag</th><th>Central</th><th>Sensor</th><th>Estado</th><th></th></tr></thead><tbody id="tcLista"><tr><td colspan="5" class="vacio">Cargando…</td></tr></tbody></table></div>`;
  let h;
  const buscar = async () => {
    const c = $('#tcCentral').value, q = $('#tcBuscar').value.trim();
    // 09-12-2026: al entrar se muestran todos los tags; la central y la búsqueda solo filtran.
    const ts = await ct('tags?' + new URLSearchParams({ central: c, q }));
    $('#tcLista').innerHTML = ts.length ? ts.map(t => `<tr><td><a href="#/tags/temperatura/${enc(t.tid)}"><b>${esc(t.tag)}</b></a><div class="sub">${esc(t.tid)} · ${esc(t.descripcion || '')}</div></td><td>${esc(t.central || '')} ${esc(t.unidad_gen || '')}</td>
      <td>${t.con_sensor ? esc([t.sensor_fabricante, t.sensor_modelo].filter(Boolean).join(' ') || t.sensor_elemento || 'Sin marca ni modelo') + `<div class="sub">${t.sensor_serie ? 'S/N ' + esc(t.sensor_serie) : 'sin serie'}</div>` : '<span class="sub">Sin sensor</span>'}</td><td>${esc(t.estado_cal || '')}</td>
      <td style="text-align:right">${t.estado_cal !== 'no_aplica' ? `<button onclick="irA('#/temperatura/preparar/${enc(t.tid)}')">Preparar</button>` : ''}</td></tr>`).join('') : '<tr><td colspan="5" class="vacio">Ningún tag coincide.</td></tr>';
  };
  $('#tcCentral').onchange = buscar; $('#tcBuscar').oninput = () => { clearTimeout(h); h = setTimeout(buscar, 300); };
  await buscar();
}
/* La prueba libre (sensor sin tag) está en libres.js (fase 3, 28-12-2026): pruebaLibre() elige el banco. */

/* ================= Preparar: ficha obligatoria del sensor ================= */
let YO_CT = null;
async function camaraFoto() {
  // Cámara de la PC o una USB (se elige y se recuerda). Devuelve un data URL JPEG reducido a 1600 px.
  const dispositivos = (await navigator.mediaDevices.enumerateDevices()).filter(d => d.kind === 'videoinput');
  if (!dispositivos.length) throw new Error('No se encontró ninguna cámara.');
  return new Promise((res, rej) => {
    const elegida = localStorage.getItem('traza-camara');
    let stream = null;
    dialogo('Tomar foto', `<label>Cámara</label><select name="cam">${dispositivos.map((d, i) => `<option value="${esc(d.deviceId)}" ${d.deviceId === elegida ? 'selected' : ''}>${esc(d.label || 'Cámara ' + (i + 1))}</option>`).join('')}</select>
      <video id="vidCam" autoplay playsinline style="width:100%;margin-top:8px;border-radius:8px;background:#000"></video>`, {
      ok: 'Tomar foto', ancho: '640px',
      alAbrir: f => {
        const abrir = async () => { stream?.getTracks().forEach(t => t.stop()); try { stream = await navigator.mediaDevices.getUserMedia({ video: { deviceId: f.cam.value ? { exact: f.cam.value } : undefined, width: 1920 } }); $('#vidCam').srcObject = stream; localStorage.setItem('traza-camara', f.cam.value); } catch (e) { $('#dlgErr').textContent = e.message; } };
        f.cam.onchange = abrir; abrir();
        $('#dlg').addEventListener('close', () => { stream?.getTracks().forEach(t => t.stop()); rej(new Error('cancelada')); }, { once: true });
      },
      alAceptar: async () => {
        const vd = $('#vidCam'); if (!vd.videoWidth) throw new Error('La cámara todavía no muestra imagen.');
        res(fotoHorizontal(vd, vd.videoWidth, vd.videoHeight));   // horizontal siempre (app.js)
      }
    });
  });
}
async function vTempPreparar(v, tid) {
  // Igual que «Preparar prueba» de la Estación anterior (GestorCT\Estacion\wwwroot\preparar.js): datos técnicos del sensor (se revisan y
  // corrigen; marca, modelo y serie opcionales), inspección (fotos, revisión visual, observaciones) y confirmaciones. Sin as-found / as-left:
  // el elemento de un RTD no se ajusta. Lo escrito queda como borrador en este navegador hasta guardar la ficha.
  // 28-12-2026 (docs/PLAN_SENSORES_EN_TAG.md): el sensor son los datos del sensor del TAG; ya no hay catálogo ni «sensores libres».
  // Fase 3 (28-12-2026): #/temperatura/preparar/libre = prueba libre (sensor sin tag): se escriben los datos del sensor y una descripción.
  // La prueba queda solo en esta PC, «sin asociar», con su número PL-0001…, hasta que se asocia a un tag desde «Mis pruebas».
  const libre = tid === 'libre';
  const est = await pz('estado').catch(() => null);
  if (est?.barrido?.activo) { v.innerHTML = `<div class="panel"><div class="aviso mal">Hay una prueba de temperatura en curso: termine o detenga esa prueba antes de preparar otro tag.</div><a class="boton" href="#/temperatura">Ver la prueba</a></div>`; return; }
  const clave = 'traza-ficha-' + (libre ? 'libre' : tid);
  let b = {}; try { b = JSON.parse(localStorage.getItem(clave) || '{}'); if (Date.now() - (b.t || 0) > 7 * 864e5) b = {}; } catch { b = {}; }
  const [d0, asig] = libre ? [{ tag: {}, sensor: null }, { en_ronda: true }] : await Promise.all([ct('tags/' + enc(tid)), ct(`tags/${enc(tid)}/asignacion`)]);
  const tag = d0.tag, s = libre ? { tipo: 'RTD', elemento: 'Pt100', r0: 100, hilos: 3, ...(b.sensor || {}) } : d0.sensor;
  const fuera = !libre && !asig?.en_ronda, conSerie = !libre && serieValida(s?.serie);
  const fotos = (b.fotos || []).slice(0, 3);
  const tr = est?.trabajo, vigente = tr?.ficha && s && (libre ? tr.libre : !tr.libre && tr.tid === tid);
  v.innerHTML = `<div class="panel"><div class="cabecera"><div><h2>Preparar prueba · ${libre ? 'prueba libre (sensor sin tag)' : esc(tag.tag)} ${libre ? '' : fuera ? chip('aviso', 'Fuera de ronda') : chip('ok', 'Ronda ' + (asig.ronda?.nombre || ''))}</h2>
      <div class="sub">${libre ? 'Para un sensor que no está instalado en un tag (repuesto, sensor nuevo).' : `${esc(tid)} · ${esc(tag.central || '')} ${esc(tag.unidad_gen || '')} · ${esc(tag.descripcion || '')}`}</div></div>
      <div class="fila">${libre ? '' : `<a class="boton" href="#/tags/temperatura/${enc(tid)}">Ficha del tag</a>`}${volverAnterior('#/temperatura', 'Banco Temperatura')}</div></div>
    <div class="sub">Antes de probar, complete la <b>ficha del sensor</b> que va a poner en el pozo. Sin la ficha no se puede iniciar la prueba.</div>
    ${vigente ? `<div class="aviso ok" style="margin-top:8px">✔ Este ${libre ? 'sensor' : 'tag'} ya tiene la ficha lista (guardada a las ${new Date(tr.ficha.preparada).toLocaleTimeString('es-CR', { hour: '2-digit', minute: '2-digit' })}). <a href="#/temperatura">Ir a la prueba →</a> Si algo cambió, corríjala abajo y vuelva a guardarla.</div>` : ''}</div>
    <form id="fFicha" novalidate>
      ${fuera ? `<div class="panel"><div class="aviso">⚠ <b>Este tag no está en una ronda en curso asignada a usted.</b> La prueba quedará marcada como <b>fuera de ronda</b>.</div>
        <label>Motivo *</label><textarea name="motivo" maxlength="500" placeholder="Reemplazo del sensor por falla, solicitud de operación…">${esc(b.motivo || (tr?.tid === tid ? tr?.motivoFueraRonda || '' : ''))}</textarea></div>` : ''}
      <div class="rejilla-temp">
        <div class="panel"><div class="cabecera"><h3 style="margin:0">1. Datos técnicos del sensor</h3>
            ${s || libre ? '' : '<button type="button" id="ppRegistrar">Registrar datos del sensor…</button>'}</div>
          ${libre ? `<label class="obligatorio">Descripción de la prueba libre *</label>
            <input type="text" name="descLibre" maxlength="200" value="${esc(b.descLibre || '')}" placeholder="Por ejemplo: repuesto bodega CHDJ, caja 3">
            <div class="sub" style="margin-bottom:8px">Para reconocerla después (dónde está el sensor, para qué es). La Estación le da un número propio (PL-0001…).</div>` : ''}
          ${s ? `${camposSensorHtml(s, { serieFija: conSerie })}
            <div class="sub">${libre ? 'Escriba los datos del sensor físico. Quedan en la prueba; al asociarla a un tag pasan a ser los datos del sensor de ese tag.'
              : 'Si corrige un dato, se corrige también en los datos del sensor del tag en TRAZA (queda en el historial del sensor del tag).'}</div>
            ${libre ? '' : `<div class="pregunta"><b>¿Se cambió el sensor o es el mismo que tenía el tag? *</b>
              <div class="fila"><label class="opcion"><input type="radio" name="cambio" value="mismo" ${b.cambio === 'mismo' ? 'checked' : ''}> Es el mismo sensor</label>
                <label class="opcion"><input type="radio" name="cambio" value="cambiado" ${b.cambio === 'cambiado' ? 'checked' : ''}> Se cambió por otro</label></div>
              <div class="aviso" id="ppCambioNota" hidden>Escriba arriba los datos del sensor <b>nuevo</b> (marca, modelo y serie si los trae; R0, hilos, clase y dimensiones).
                Al guardar la ficha quedan como los datos del sensor del tag, con motivo «Se reemplazó el sensor»; los anteriores quedan en el historial del tag.</div></div>`}
            ${conSerie ? `<label class="opcion" id="ppSerieOk"><input type="checkbox" name="serieOk" ${b.serieOk ? 'checked' : ''}> Verifiqué en el sensor físico que su serie es <code>${esc(s.serie)}</code></label>`
              : libre ? '<div class="sub">La serie es opcional: escríbala si el sensor la trae.</div>' : '<div class="sub">Este sensor no tiene serie registrada (es opcional: casi nunca viene en el sensor). Si la encuentra, escríbala arriba.</div>'}
            <label class="opcion"><input type="checkbox" name="dimOk" ${b.dimOk ? 'checked' : ''}> Las dimensiones de arriba corresponden al sensor (las medí o las corregí)</label>`
          : `<div class="aviso mal">Este tag todavía no tiene los datos de su sensor. Use «Registrar datos del sensor…».</div>`}
        </div>
        <div class="panel"><h3 style="margin-top:0">2. Inspección del sensor</h3>
          <div class="sub">Fotos del sensor (de 1 a 3; obligatoria al menos una)</div>
          <div class="fotos" id="fotosT"></div>
          <div class="fila" style="margin-top:6px"><input type="file" id="archFotoT" accept="image/*" multiple hidden><button type="button" id="bArch">Agregar foto…</button><button type="button" id="bCam">📷 Tomar con la cámara</button></div>
          <h3>Revisión visual</h3>
          <table class="revision"><tbody>${[['vaina', 'Vaina / funda', 'Sin golpes, dobleces ni corrosión'], ['cabezal', 'Cabezal y borneras', 'Tapa, borneras y prensaestopas en buen estado'], ['cable', 'Cable y conexión', 'Aislamiento sin cortes; conexión firme']]
            .map(([k, n, ay]) => `<tr><td><b>${n}</b><div class="sub">${ay}</div></td>${[['bien', 'Bien'], ['danado', 'Con daño'], ['na', 'No aplica']].map(([vv, t]) => `<td><label class="opcion"><input type="radio" name="rev_${k}" value="${vv}" ${b['rev_' + k] === vv ? 'checked' : ''}> ${t}</label></td>`).join('')}</tr>`).join('')}</tbody></table>
          <label>Observaciones del sensor *</label>
          <textarea name="obs" maxlength="2000" placeholder="Estado general, marcas, daños, lo que vio al sacarlo…">${esc(b.obs || '')}</textarea>
          <div class="fila" style="margin-top:6px"><button type="button" id="sinObsT">Sin observaciones</button></div>
        </div>
      </div>
      <div class="panel"><div class="aviso" id="faltaT"></div><div class="msg-error" id="fichaErr"></div>
        <div class="acciones"><button type="button" id="bBorrar">Borrar borrador</button><button class="primario" id="bListo">Guardar ficha e ir a la prueba</button></div></div>
    </form>`;
  const f = $('#fFicha');
  if (s) reglasRtd(f);
  const leer = () => ({ descLibre: f.descLibre?.value || '', motivo: f.motivo?.value || '', obs: f.obs.value, dimOk: !!f.dimOk?.checked, serieOk: f.serieOk ? f.serieOk.checked : null,
    cambio: f.querySelector('[name=cambio]:checked')?.value || '', rev_vaina: f.rev_vaina.value, rev_cabezal: f.rev_cabezal.value, rev_cable: f.rev_cable.value });
  const guardarBorrador = () => {
    const d = { ...leer(), t: Date.now(), ...(libre ? { sensor: leerCamposSensor(f) } : {}) };   // libre: también los datos del sensor escritos
    try { localStorage.setItem(clave, JSON.stringify({ ...d, fotos })); } catch { try { localStorage.setItem(clave, JSON.stringify(d)); } catch { } }   // sin espacio: sin las fotos
  };
  const faltan = () => {
    if (!s) return [libre ? 'elegir el sensor' : 'registrar el sensor del tag'];
    const d = leer(), o = leerCamposSensor(f), l = [];
    if (libre && d.descLibre.trim().length < 3) l.push('la descripción de la prueba libre');
    if (o.tipo !== 'RTD') l.push('tipo RTD (por ahora el banco solo prueba RTD)');
    else if (o.r0 == null || o.hilos == null || !o.clase) l.push('R0, hilos y clase IEC 60751');
    if (!libre && !d.cambio) l.push('responder si se cambió el sensor o es el mismo');
    if (d.serieOk === false && d.cambio !== 'cambiado') l.push('confirmar la serie del sensor físico');
    if (!d.dimOk) l.push('confirmar las dimensiones');
    if (!fotos.length) l.push('al menos una foto del sensor');
    const sinRev = ['vaina', 'cabezal', 'cable'].filter(k => !d['rev_' + k]); if (sinRev.length) l.push('revisión visual: ' + sinRev.join(', '));
    if (d.obs.trim().length < 3) l.push('observaciones (o «Sin observaciones»)');
    else if (['vaina', 'cabezal', 'cable'].some(k => d['rev_' + k] === 'danado') && d.obs.trim().length < 10) l.push('describir el daño en las observaciones');
    if (fuera && d.motivo.trim().length < 3) l.push('el motivo de la prueba fuera de ronda');
    return l;
  };
  const actualizar = () => {
    const l = faltan(); $('#faltaT').innerHTML = l.length ? `<b>Falta para poder probar (${l.length}):</b> ${l.map(esc).join(' · ')}` : '<b>✔ Ficha completa.</b>';
    $('#faltaT').className = 'aviso ' + (l.length ? '' : 'ok'); $('#bListo').disabled = !!l.length;
    // Sensor cambiado: se escriben los datos del nuevo (la serie se puede cambiar) y no se confirma la serie anterior.
    const otro = leer().cambio === 'cambiado', n = $('#ppCambioNota'); if (n) n.hidden = !otro;
    const se = f.querySelector('[name=serie]'); if (se && conSerie) { se.readOnly = !otro; se.title = otro ? '' : 'Si el sensor físico es otro, marque «Se cambió por otro»'; }
    const so = $('#ppSerieOk'); if (so) so.hidden = otro;
  };
  const pintarFotos = () => {
    $('#fotosT').innerHTML = fotos.map((d, i) => `<figure><img src="${d}" alt="Foto ${i + 1}"><button type="button" class="chico" data-i="${i}" title="Quitar la foto">✕</button></figure>`).join('') || '<div class="sub">Sin fotos todavía.</div>';
    $('#bArch').disabled = $('#bCam').disabled = fotos.length >= 3; actualizar();
  };
  $('#fotosT').onclick = e => { const x = e.target.closest('button'); if (x) { fotos.splice(+x.dataset.i, 1); pintarFotos(); guardarBorrador(); } };
  $('#bArch').onclick = () => $('#archFotoT').click();
  $('#archFotoT').onchange = async e => { for (const a of e.target.files) { if (fotos.length >= 3) { toast('Máximo 3 fotos.', true); break; } try { fotos.push(await reducirFoto(a)); } catch { toast('No se pudo leer la imagen.', true); } } e.target.value = ''; pintarFotos(); guardarBorrador(); };
  $('#bCam').onclick = async () => { if (fotos.length >= 3) { toast('Máximo 3 fotos.', true); return; } try { fotos.push(await camaraFoto()); pintarFotos(); guardarBorrador(); } catch (e) { if (e.message !== 'cancelada') toast(e.message, true); } };
  $('#sinObsT').onclick = () => { f.obs.value = 'Sin observaciones.'; actualizar(); guardarBorrador(); };
  $('#bBorrar').onclick = () => { localStorage.removeItem(clave); navegar(); };
  $('#ppRegistrar')?.addEventListener('click', () => { guardarBorrador(); formSensor(null, tag, () => navegar()); });
  f.oninput = f.onchange = () => { actualizar(); guardarBorrador(); };
  pintarFotos();
  f.onsubmit = async ev => {
    ev.preventDefault(); $('#fichaErr').textContent = '';
    if (faltan().length) return;
    const bt = $('#bListo'); bt.disabled = true; bt.textContent = 'Guardando…';
    try {
      if (libre) {
        // Prueba libre: TRAZA solo revisa los datos del sensor (no guarda nada); la prueba queda en esta PC hasta asociarla a un tag.
        const o = leerCamposSensor(f), d = leer();
        const r = await api('/api/temperatura/libre', { json: { descripcion: d.descLibre.trim(), sensor: o,
          ficha: { observaciones: d.obs.trim(), revision: { vaina: d.rev_vaina, cabezal: d.rev_cabezal, cable: d.rev_cable }, serieConfirmada: serieValida(o.serie),
            dimensionesConfirmadas: d.dimOk, sensorCambiado: null, fotos: fotos.map(x => ({ mime: 'image/jpeg', datos: x })) } } });
        localStorage.removeItem(clave);
        toast(`✓ Prueba libre ${r?.trabajo?.tag || ''} preparada. Conecte el pozo y configure la prueba.`);
        irA('#/temperatura'); return;
      }
      // 1) Datos del sensor del tag: si se corrigieron o el sensor es otro, se actualizan en TRAZA (quedan en el historial del sensor del tag).
      const o = leerCamposSensor(f), d = leer(), otro = d.cambio === 'cambiado';
      if (sensorCambio(o, s)) await guardarSensorTag(tag, o, otro ? 'reemplazo' : 'correccion', 'Al preparar la prueba en la Estación');
      // 2) Trabajo con la ficha: el portal lo valida con los datos del sensor del tag (y TRAZA otra vez al recibir la prueba). Va al agente del pozo.
      await api('/api/temperatura/trabajo', { json: {
        tid, libre: false, momento: '', motivoFueraRonda: fuera ? d.motivo.trim() : null,
        // serieConfirmada: la casilla, o la serie recién escrita (la leyó del sensor físico); sin serie no se confirma nada.
        ficha: { observaciones: d.obs.trim(), revision: { vaina: d.rev_vaina, cabezal: d.rev_cabezal, cable: d.rev_cable },
          serieConfirmada: otro ? serieValida(o.serie) : d.serieOk ?? (serieValida(o.serie) && !serieValida(s.serie)), dimensionesConfirmadas: d.dimOk,
          sensorCambiado: libre ? null : d.cambio === 'cambiado', fotos: fotos.map(x => ({ mime: 'image/jpeg', datos: x })) } } });
      localStorage.removeItem(clave);
      toast('✓ Ficha guardada. Conecte el pozo y configure la prueba.');
      irA('#/temperatura');
    } catch (e) { $('#fichaErr').textContent = e.message; }
    finally { bt.disabled = false; bt.textContent = 'Guardar ficha e ir a la prueba'; }
  };
}

/* ================= Prueba de temperatura en «Mis pruebas» ================= */
// El informe es el mismo de la Estación anterior y del portal TRAZA (GestorCT\Comun\informe.js).
async function vPruebaTemp(v, d) {
  const e = d.entrada;
  const puedeEnviar = e.estado === 'sin_enviar', puedeReintentar = e.estado === 'pendiente' || e.estado === 'rechazada';
  v.innerHTML = `<div class="panel"><div class="cabecera"><div><h2>${esc(e.tag || e.numeroLibre || 'Prueba libre')} · ${esc(MOMENTO[e.fase] || e.fase)} ${chipRes(e.resultado)} ${e.simulada ? chip('sim', 'Práctica') : ''}</h2>
      <div class="sub">Temperatura · ${esc(TIPO_T[e.tipo] || e.tipo)} · ${esc(e.tid || '')} · ${esc(e.central || '')} · ${esc(e.descripcion || '')}</div></div>
      <div class="fila">${volverAnterior('#/pruebas', 'Mis pruebas')}</div></div>
    <div class="aviso ${e.estado === 'recibida' ? 'ok' : e.estado === 'rechazada' ? 'mal' : ''}"><b>${esc(EST_REG[e.estado] || e.estado)}</b>
      ${e.estado === 'recibida' ? ` · TRAZA la recibió el ${fFecha(e.recibida)} con la misma huella (${esc(e.hash.slice(0, 16))}…). Estado en TRAZA: ${esc(e.estadoServidor || '')}.` : ''}
      ${e.estado === 'sin_enviar' ? ' · Revísela, escriba sus observaciones y envíela, o descártela.' : ''}
      ${e.error ? `<div>${esc(e.error)}</div>` : ''}${e.estado === 'descartada' ? ` · ${esc(e.motivoDescarte)}<div class="sub">${e.descarteAvisado ? (e.errorAviso ? esc(e.errorAviso) : 'TRAZA tiene el aviso del descarte.') : 'Aviso a TRAZA pendiente' + (e.errorAviso ? ': ' + esc(e.errorAviso) : ' (se envía solo).')}</div>` : ''}</div>
    ${cajaLibre(e)}
    <dl class="datos"><dt>Ronda</dt><dd>${e.estado === 'sin_asociar' ? 'Prueba libre: se decide al asociarla a un tag' : e.fueraRonda ? `Fuera de ronda: ${esc(e.motivoFueraRonda)}` : esc(e.ronda || '—')}</dd>
      <dt>Terminación</dt><dd>${esc(e.terminacion || '')} · ${e.nPuntos} puntos · ${e.nMuestras} muestras</dd>
      <dt>Archivo</dt><dd><code>${esc(e.archivo)}.json</code> · <a href="/api/registro/${e.id}/json">JSON</a> · <a href="/api/registro/${e.id}/excel">Excel</a></dd>
      <dt>Huella SHA-256</dt><dd><code>${esc(e.hash)}</code></dd>${e.observaciones ? `<dt>Observaciones</dt><dd>${esc(e.observaciones)}</dd>` : ''}
      ${e.estado === 'recibida' ? '<dt>Revisión en TRAZA</dt><dd id="revT"><span class="sub">consultando…</span></dd>' : ''}</dl></div>
    <div class="panel">
      ${puedeEnviar ? `<label>Observaciones (opcional; viajan selladas con la prueba)</label><textarea id="obsEnvioT" maxlength="2000"></textarea>` : ''}
      <div class="acciones">
        ${e.estado === 'recibida' ? `<a class="boton" href="${esc(INFO.traza)}/ct/#/prueba/${enc(e.id)}" target="_blank" rel="noopener">Ver en TRAZA ${icono('externo')}</a>` : ''}
        <button id="bImpT">🖨 Imprimir informe</button>
        ${e.estado !== 'descartada' ? '<button id="bEtiquetaT">🏷 Imprimir etiqueta</button>' : ''}
        ${puedeEnviar || puedeReintentar ? '<button class="peligro" id="bDescartarT">Descartar…</button>' : ''}
        ${puedeReintentar ? '<button class="primario" id="bReintentarT">Reintentar el envío</button>' : ''}
        ${puedeEnviar ? '<button class="primario" id="bEnviarT">Enviar a TRAZA</button>' : ''}
      </div></div>
    <div class="panel informe-ct" id="infT"><div class="vacio">Armando el informe…</div></div>`;
  const extra = { tag: e.tag, tid: e.tid, central: e.central, descripcion: e.descripcion, tecnico: e.tecnicoNombre, ronda: e.ronda, estado: e.simulada ? 'simulada' : e.estado === 'recibida' ? e.estadoServidor || 'recibida' : e.estado, hash: e.estado === 'recibida' ? e.hash : null, fuera_ronda: e.fueraRonda, motivo_fuera_ronda: e.motivoFueraRonda };
  // R3b: lo que decidió el ingeniero y, si se puede, «Corregir…» (no mide de nuevo: TRAZA guarda una revisión nueva con su motivo).
  if (e.estado === 'recibida') revisionServidor([e]).then(rv => {
    const box = $('#revT'); if (!box?.isConnected) return;
    const sv = rv[e.id];
    box.innerHTML = celdaRevision(e, sv, sv?.estado === 'rechazada') + (puedeCorregir(e, sv)
      ? ` <a class="boton chico" href="#/temperatura/corregir/${enc(e.id)}" title="Tag equivocado, datos o clase del sensor, ficha u observaciones">Corregir…</a>` : '');
  });
  let pq = null;
  try {
    // El JSON completo (con las fotos de la ficha): es lo que el informe muestra, igual que en la Estación anterior.
    [pq] = await Promise.all([api(`/api/registro/${e.id}/json`), cargarInformeCt()]);
    $('#infT').innerHTML = GestorCTInforme.html(pq, extra);
  } catch (er) { $('#infT').innerHTML = `<div class="aviso mal">No se pudo armar el informe: ${esc(er.message)}</div>`; }
  $('#bImpT').onclick = () => pq ? GestorCTInforme.imprimir(pq, extra) : toast('El informe no está listo.', true);
  $('#bEnviarT')?.addEventListener('click', async ev => {
    ev.target.disabled = true;
    try { const r = await api(`/api/registro/${e.id}/enviar`, { json: { observaciones: $('#obsEnvioT').value } }); toast(r.estado === 'recibida' ? '✔ Enviada con éxito: TRAZA confirmó la huella.' : (EST_REG[r.estado] || r.estado) + (r.error ? ': ' + r.error : ''), r.estado !== 'recibida'); navegar(); }
    catch (er) { toast(er.message, true); ev.target.disabled = false; }
  });
  $('#bReintentarT')?.addEventListener('click', async ev => {
    ev.target.disabled = true;
    try { const r = await api(`/api/registro/${e.id}/reintentar`, { method: 'POST' }); toast(r.estado === 'recibida' ? '✔ Enviada con éxito.' : r.error || r.estado, r.estado !== 'recibida'); navegar(); }
    catch (er) { toast(er.message, true); ev.target.disabled = false; }
  });
  $('#bDescartarT')?.addEventListener('click', () => dialogo('Descartar la prueba', `<div class="sub">La prueba no se envía. Queda en esta PC marcada como descartada, por trazabilidad, y TRAZA recibe el aviso.</div>
      <div class="fila" style="margin:8px 0">${['Práctica', 'Sensor mal conectado', 'Falla del pozo', 'Se repetirá'].map(m => `<button type="button" class="chico" onclick="this.form.motivo.value='${m}'">${m}</button>`).join('')}</div>
      <label>Motivo</label><input type="text" name="motivo" maxlength="500" required>`,
    { ok: 'Descartar', alAceptar: async fd => { await api(`/api/registro/${e.id}/descartar`, { json: { motivo: fd.get('motivo') } }); navegar(); } }));
  $('#bEtiquetaT')?.addEventListener('click', () => etiqueta(e.id));
}
function cargarInformeCt() {
  if (window.GestorCTInforme) return Promise.resolve();
  return new Promise((ok, mal) => { const s = document.createElement('script'); s.src = '/comun/informe.js?v=28'; s.onload = ok; s.onerror = () => mal(new Error('No se pudo cargar el informe (comun/informe.js).')); document.head.appendChild(s); });
}

/* ================= Registro en el router y arranque ================= */
RUTAS.push([/^#\/temperatura$/, vTemperatura], [/^#\/pruebas\/ronda\/(\d+)\/temperatura$/, vTempRonda],
  [/^#\/temperatura\/ronda\/(\d+)$/, (v, id) => location.replace(rutaRonda(id, 'temperatura'))],[/^#\/tags\/temperatura$/, vTempTags], [/^#\/temperatura\/tags$/, () => location.replace("#/tags/temperatura")], [/^#\/temperatura\/preparar\/([^?]+)$/, vTempPreparar]);
ct('yo').then(y => { YO_CT = y; }).catch(() => { });
conectarStream();
