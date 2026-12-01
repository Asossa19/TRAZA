'use strict';
// Monitor del Pozo · interfaz. Recibe muestras por Server-Sent Events (/api/stream) y controla el 9143 por la API local.
const $ = id => document.getElementById(id);
const num = v => (typeof v === 'number' && isFinite(v)) ? v : null;
const f = (v, d = 3) => num(v) === null ? '—' : v.toFixed(d);
const fs = (v, d = 3) => num(v) === null ? '—' : (v > 0 ? '+' : '') + v.toFixed(d);
const hms = s => { s = Math.max(0, Math.round(s)); const h = Math.floor(s / 3600), m = Math.floor(s % 3600 / 60), x = s % 60; return (h ? h + ':' + String(m).padStart(2, '0') : m) + ':' + String(x).padStart(2, '0'); };

let estado = null, pausa = false, ultimaEst = null;
const serie = { t: [], temp: [], sp: [], calor: [], est: [], ref: [], uut: [] };
const MAX_PUNTOS = 20000;

/* ---------- API ---------- */
async function api(url, body) {
  const r = await fetch(url, body === undefined ? {} : { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
  const j = await r.json().catch(() => ({}));
  if (!r.ok) throw new Error(j.error || ('HTTP ' + r.status));
  return j;
}
async function accion(fn, okMsg) {
  try { const r = await fn(); if (r && r.conectado !== undefined) aplicarEstado(r); if (okMsg) { evento('ok', okMsg); aviso('ok', '✓ ' + okMsg, 3500); } return r; }
  catch (e) { evento('error', e.message); aviso('error', e.message); }
}

/* ---------- Avisos y confirmaciones que NO bloquean la página ----------
   confirm()/alert() del navegador congelan la página (la gráfica deja de actualizarse mientras están abiertos).
   En su lugar: avisos flotantes y confirmación en el propio botón (1.er clic arma, 2.º clic dentro de 5 s ejecuta). */
function aviso(nivel, texto, ms = 6000) {
  const d = document.createElement('div'); d.className = 'toast ' + nivel; d.textContent = texto;
  d.onclick = () => d.remove(); $('avisos').append(d); setTimeout(() => d.remove(), ms);
}
function confirmarEnBoton(btn, { etiqueta = '¿Confirmar? Clic de nuevo', detalle, pasos = 1 } = {}, ejecutar) {
  const n = (+btn.dataset.armado || 0) + 1;
  clearTimeout(btn._t);
  if (n <= pasos) {
    if (!btn.dataset.original) btn.dataset.original = btn.innerHTML;
    btn.dataset.armado = n; btn.classList.add('armado');
    btn.textContent = pasos > 1 ? `${etiqueta} (${n}/${pasos})` : etiqueta;
    if (detalle && n === 1) aviso('info', detalle, 5000);
    btn._t = setTimeout(() => desarmar(btn), 5000);
    return;
  }
  desarmar(btn); ejecutar();
}
function desarmar(btn) {
  clearTimeout(btn._t);
  if (btn.dataset.original) btn.innerHTML = btn.dataset.original;
  delete btn.dataset.armado; delete btn.dataset.original; btn.classList.remove('armado');
}

/* ---------- Gráficas ---------- */
const css = n => getComputedStyle(document.documentElement).getPropertyValue(n).trim();
Chart.defaults.font.family = '"Segoe UI", system-ui, sans-serif';
Chart.defaults.font.size = 11;
Chart.defaults.animation = false;
function ejes(yTitulo) {
  return {
    x: { type: 'linear', grid: { display: false }, ticks: { color: css('--tenue'), maxTicksLimit: 10, callback: v => v < 0 ? '' : hms(v) } },
    y: { grid: { color: css('--grid') }, ticks: { color: css('--tenue') }, title: { display: true, text: yTitulo, color: css('--tenue') } }
  };
}
const gTemp = new Chart($('gTemp'), {
  type: 'line',
  data: { datasets: [
    { label: 'Temperatura', data: [], borderColor: '#1f6fd1', borderWidth: 2, pointRadius: 0, tension: 0 },
    { label: 'Consigna', data: [], borderColor: '#8a9099', borderDash: [6, 4], borderWidth: 1.5, pointRadius: 0 },
    { label: 'Sup', data: [], borderColor: 'rgba(22,131,74,.5)', borderDash: [2, 3], borderWidth: 1, pointRadius: 0, fill: '+1', backgroundColor: 'rgba(22,131,74,.08)' },
    { label: 'Inf', data: [], borderColor: 'rgba(22,131,74,.5)', borderDash: [2, 3], borderWidth: 1, pointRadius: 0 },
    { label: 'Estable', data: [], type: 'scatter', pointRadius: 2.5, pointBackgroundColor: '#16834a', borderWidth: 0 },
    { label: 'Referencia CH1', data: [], borderColor: '#7c3aed', borderWidth: 1.5, pointRadius: 0, tension: 0 },
    { label: 'PT100 CH2', data: [], borderColor: '#d43d7a', borderWidth: 1.5, pointRadius: 0, tension: 0 }
  ] },
  options: {
    responsive: true, maintainAspectRatio: false, parsing: false, normalized: true,
    interaction: { mode: 'nearest', axis: 'x', intersect: false },
    plugins: { legend: { display: false }, decimation: { enabled: true, algorithm: 'min-max' },
      tooltip: { filter: i => [0, 1, 5, 6].includes(i.datasetIndex), callbacks: { title: i => 't = ' + hms(i[0].parsed.x), label: i => i.dataset.label + ': ' + i.parsed.y.toFixed(3) + ' °C' } } },
    scales: ejes('°C')
  }
});
const gErr = new Chart($('gErrUut'), {
  type: 'line',
  data: { datasets: [
    { label: 'Error PT100', data: [], borderColor: '#d43d7a', borderWidth: 1.5, pointRadius: 0 },
    { label: '+Tol. B', data: [], borderColor: 'rgba(192,50,47,.5)', borderDash: [4, 3], borderWidth: 1, pointRadius: 0 },
    { label: '−Tol. B', data: [], borderColor: 'rgba(192,50,47,.5)', borderDash: [4, 3], borderWidth: 1, pointRadius: 0 },
    { label: 'Sensor asentado', data: [], type: 'scatter', pointRadius: 5, pointStyle: 'triangle', pointBackgroundColor: '#16834a', borderWidth: 0 }
  ] },
  options: { responsive: true, maintainAspectRatio: false, parsing: false, plugins: { legend: { display: false },
    tooltip: { filter: i => i.datasetIndex === 0 || i.datasetIndex === 3, callbacks: { title: i => 't = ' + hms(i[0].parsed.x),
      label: i => i.datasetIndex === 3 ? `Sensor asentado · Δt ${hms(i.raw.dt)} (grada ${i.raw.sp} °C)` : 'CH2 − CH1: ' + fs(i.parsed.y, 3) + ' °C' } } },
    scales: ejes('error °C') }
});
// Tolerancia IEC 60751 de la clase del sensor que se está probando (la misma del informe); sin sensor elegido, clase B.
const TOL_IEC = { AA: [0.10, 0.0017], A: [0.15, 0.002], B: [0.30, 0.005], C: [0.60, 0.01], 'Estándar': [1.0, 0.015] };   // Estándar: clase interna de Coopelesca
const claseGraf = () => { const s = estado?.barrido?.activo ? estado.barrido.sensor : estado?.sensor; const c = s?.claseObjetivo; return TOL_IEC[c] ? c : c === 'NA' ? 'C' : 'B'; };
const tolClase = (c, t) => TOL_IEC[c][0] + TOL_IEC[c][1] * Math.abs(t);

let pendiente = false;
function redibujar(forzar) {
  if (pendiente || (pausa && forzar !== true)) return;
  pendiente = true;
  requestAnimationFrame(() => {
    pendiente = false;
    const v = ventanaS(), n = serie.t.length;
    if (!n) { [gTemp, gErr].forEach(g => { g.data.datasets.forEach(d => d.data = []); g.update(); }); return; }
    // La ventana siempre mide lo pedido (aunque haya menos datos); las marcas de tiempo negativas no se rotulan.
    // Con zoom activo se muestra el tramo elegido (fijo); sin zoom, la ventana en vivo.
    const z = zVivo.z;
    const tFin = z ? z.fin : serie.t[n - 1], tIni = z ? z.ini : v > 0 ? tFin - v : serie.t[0];
    let i0 = 0; while (i0 < n && serie.t[i0] < tIni) i0++;
    let i1 = n; if (z) while (i1 > i0 && serie.t[i1 - 1] > tFin) i1--;
    const exa = estado?.ajustes?.exactitudEquipoC ?? 0.2, banda = $('gBanda').checked, clase = claseGraf();
    gErr.data.datasets[1].label = `+Tol. ${clase}`; gErr.data.datasets[2].label = `−Tol. ${clase}`;
    const T = [], S = [], Su = [], In = [], E = [], R = [], U = [], D = [], Bp = [], Bm = [];
    for (let i = i0; i < i1; i++) {
      const x = serie.t[i];
      if (serie.ref[i] !== null) R.push({ x, y: serie.ref[i] });
      if (serie.uut[i] !== null) U.push({ x, y: serie.uut[i] });
      if (serie.ref[i] !== null && serie.uut[i] !== null) {
        D.push({ x, y: serie.uut[i] - serie.ref[i] });
        Bp.push({ x, y: tolClase(clase, serie.ref[i]) }); Bm.push({ x, y: -tolClase(clase, serie.ref[i]) });
      }
      if (serie.temp[i] !== null) T.push({ x, y: serie.temp[i] });
      if (serie.sp[i] !== null) { S.push({ x, y: serie.sp[i] }); if (banda) { Su.push({ x, y: serie.sp[i] + exa }); In.push({ x, y: serie.sp[i] - exa }); } }
      if (serie.est[i] && serie.temp[i] !== null) E.push({ x, y: serie.temp[i] });
    }
    const ds = gTemp.data.datasets;
    ds[0].data = T; ds[1].data = S; ds[2].data = Su; ds[3].data = In; ds[4].data = E; ds[5].data = R; ds[6].data = U;
    // Durante una rampa, el servidor ya registra la consigna efectiva (continua), así que la línea de consigna es la rampa.
    [gTemp, gErr].forEach(g => { g.options.scales.x.min = tIni; g.options.scales.x.max = tFin; });
    if ($('gAuto').checked) { delete gTemp.options.scales.y.min; delete gTemp.options.scales.y.max; }
    gErr.data.datasets[0].data = D; gErr.data.datasets[1].data = Bp; gErr.data.datasets[2].data = Bm;
    // Marcas de asentamiento del error en cada grada: t = inicio de grada + Δt sensor.
    gErr.data.datasets[3].data = (estado?.barrido?.resultados || []).filter(r => num(r.asentSensorS) !== null && num(r.tInicioS) !== null && r.est?.sensor)
      .map(r => ({ x: r.tInicioS + r.asentSensorS, y: r.est.sensor.error, dt: r.asentSensorS, sp: r.consigna }));
    gTemp.update('none'); gErr.update('none');
  });
}

function ventanaS() {
  const v = +$('gVentana').value;
  $('gVentanaPerL').hidden = v !== -1;
  return v === -1 ? Math.max(1, +$('gVentanaPer').value || 1) * 60 : v;
}

/* ---------- Zoom de las gráficas (eje de tiempo compartido) ----------
   Arrastrar sobre una gráfica: acerca ese tramo en todas las gráficas del grupo.
   Ctrl + rueda: acerca/aleja alrededor del cursor. Mayús + rueda o Mayús + arrastrar: desplaza.
   Doble clic o "Restablecer": vuelve a la vista normal. El eje Y se ajusta a los datos del tramo. */
function zoomGrupo(graficas, { rango, aplicar, barra, ayuda }) {
  const g = { z: null };
  const pintarBarra = () => {
    if (!barra) return;
    barra.classList.toggle('activo', !!g.z);
    barra.querySelector('.zoom-txt').textContent = g.z
      ? `Zoom ${hms(g.z.ini)} – ${hms(g.z.fin)} (tramo de ${hms(g.z.fin - g.z.ini)})`
      : ayuda;
    barra.querySelectorAll('button').forEach(b => b.hidden = !g.z);
  };
  const fijar = z => {
    if (z) {
      const r = rango(); if (!r) return;
      const span = Math.max(5, z.fin - z.ini);
      if (span >= r.fin - r.ini) z = null;
      else { let ini = Math.max(r.ini, z.ini); if (ini + span > r.fin) ini = r.fin - span; z = { ini, fin: ini + span }; }
    }
    g.z = z; pintarBarra(); aplicar();
  };
  barra?.addEventListener('click', e => {
    const a = e.target.closest('button')?.dataset.z; if (!a || !g.z) return;
    const s = g.z.fin - g.z.ini;
    if (a === 'reset') fijar(null);
    else if (a === 'alejar') fijar({ ini: g.z.ini - s / 2, fin: g.z.fin + s / 2 });
    else { const d = (a === 'izq' ? -1 : 1) * s / 2; fijar({ ini: g.z.ini + d, fin: g.z.fin + d }); }
  });
  let arr = null;
  const dentro = (ch, x, y) => { const a = ch.chartArea; return a && x >= a.left && x <= a.right && y >= a.top && y <= a.bottom; };
  for (const ch of graficas) {
    const cv = ch.canvas, sel = document.createElement('div');
    sel.className = 'zoom-sel'; sel.hidden = true; cv.parentElement.append(sel);
    cv.addEventListener('mousedown', e => {
      if (e.button !== 0 || !dentro(ch, e.offsetX, e.offsetY)) return;
      e.preventDefault();
      arr = { ch, sel, x0: e.offsetX, x1: e.offsetX, pan: e.shiftKey && !!g.z, z0: g.z };
      if (arr.pan) cv.classList.add('arrastrando');
    });
    cv.addEventListener('dblclick', e => { if (dentro(ch, e.offsetX, e.offsetY)) fijar(null); });
    cv.addEventListener('wheel', e => {
      if (!(e.ctrlKey || e.shiftKey) || !dentro(ch, e.offsetX, e.offsetY)) return;
      e.preventDefault();
      const a = ch.chartArea, sx = ch.scales.x, ini = g.z?.ini ?? sx.min, fin = g.z?.fin ?? sx.max, s = fin - ini;
      if (e.shiftKey) { const d = Math.sign(e.deltaY || e.deltaX) * s * 0.15; fijar({ ini: ini + d, fin: fin + d }); return; }
      const c = sx.getValueForPixel(Math.min(a.right, Math.max(a.left, e.offsetX))), f = e.deltaY > 0 ? 1.25 : 0.8;
      fijar({ ini: c - (c - ini) * f, fin: c + (fin - c) * f });
    }, { passive: false });
  }
  window.addEventListener('mousemove', e => {
    if (!arr) return;
    const { ch, sel } = arr, a = ch.chartArea, rc = ch.canvas.getBoundingClientRect();
    const x = Math.min(a.right, Math.max(a.left, e.clientX - rc.left)); arr.x1 = x;
    if (arr.pan) {
      const d = (arr.x0 - x) / (a.right - a.left) * (arr.z0.fin - arr.z0.ini);
      fijar({ ini: arr.z0.ini + d, fin: arr.z0.fin + d }); return;
    }
    const l = Math.min(arr.x0, x), w = Math.abs(x - arr.x0);
    Object.assign(sel.style, { left: l + 'px', width: w + 'px', top: a.top + 'px', height: (a.bottom - a.top) + 'px' });
    sel.hidden = w < 4;
    const t0 = ch.scales.x.getValueForPixel(l), t1 = ch.scales.x.getValueForPixel(l + w);
    sel.textContent = w > 70 ? `${hms(t0)} – ${hms(t1)}` : '';
  });
  window.addEventListener('mouseup', () => {
    if (!arr) return;
    const { ch, sel, x0, x1, pan } = arr; arr = null; sel.hidden = true; ch.canvas.classList.remove('arrastrando');
    if (pan || Math.abs(x1 - x0) < 6) return;
    const t0 = ch.scales.x.getValueForPixel(Math.min(x0, x1)), t1 = ch.scales.x.getValueForPixel(Math.max(x0, x1));
    fijar({ ini: t0, fin: t1 });
  });
  pintarBarra();
  return { get z() { return g.z; }, fijar };
}
const zVivo = zoomGrupo([gTemp, gErr], {
  rango: () => serie.t.length ? { ini: serie.t[0], fin: serie.t[serie.t.length - 1] } : null,
  aplicar: () => redibujar(true), barra: $('gZoom'),
  ayuda: 'Arrastre sobre la gráfica para acercar un tramo · Ctrl + rueda: acercar/alejar · doble clic: restablecer'
});

/* ---------- Imagen de las gráficas (para portapapeles, PNG e informe) ---------- */
function imagenGraficas(titulo) {
  const lienzos = [$('gTemp'), ...(estado?.canales?.proceso && estado?.conectado ? [$('gErrUut')] : [])];
  const esc = 2, ancho = Math.max(...lienzos.map(c => c.width)), cab = 70 * esc / 2 * 1.2;
  const alto = cab + lienzos.reduce((s, c) => s + c.height + 8, 0);
  const out = document.createElement('canvas'); out.width = ancho; out.height = alto;
  const g = out.getContext('2d');
  g.fillStyle = css('--superficie') || '#fff'; g.fillRect(0, 0, ancho, alto);
  const px = ancho / 900;
  g.fillStyle = css('--texto'); g.font = `600 ${Math.round(16 * px)}px Segoe UI, sans-serif`;
  g.fillText(titulo || 'Monitor del Pozo · Fluke 9143', 12 * px, 24 * px);
  g.fillStyle = css('--texto2'); g.font = `${Math.round(12 * px)}px Segoe UI, sans-serif`;
  const leyenda = ['Bloque (azul)', 'Consigna (gris)', ...(estado?.canales?.proceso ? ['Referencia CH1 (morado)', 'PT100 CH2 (rosa)'] : [])].join(' · ');
  g.fillText(`${estado?.idn || ''} · ${new Date().toLocaleString()} · ${leyenda}`, 12 * px, 46 * px);
  let y = cab;
  for (const c of lienzos) { g.drawImage(c, 0, y); y += c.height + 8; }
  return out;
}
const aBlob = c => new Promise(r => c.toBlob(r, 'image/png'));
async function copiarImagen(canvas) {
  try {
    await navigator.clipboard.write([new ClipboardItem({ 'image/png': aBlob(canvas) })]);
    evento('ok', 'Imagen de las gráficas copiada al portapapeles');
  } catch (e) { evento('error', 'No se pudo copiar la imagen: ' + e.message); descargarImagen(canvas); }
}
function descargarImagen(canvas) {
  const a = document.createElement('a'); a.href = canvas.toDataURL('image/png');
  a.download = `pozo_${new Date().toISOString().slice(0, 19).replace(/[:T]/g, '')}.png`; a.click();
}

function agregar(m) {
  serie.t.push(m.t); serie.temp.push(num(m.temp)); serie.sp.push(num(m.consigna)); serie.calor.push(num(m.calor)); serie.est.push(!!m.estableEquipo);
  serie.ref.push(num(m.ref)); serie.uut.push(num(m.uut));
  if (serie.t.length > MAX_PUNTOS) Object.values(serie).forEach(a => a.shift());
}
function limpiarSerie() { Object.values(serie).forEach(a => a.length = 0); zVivo.fijar(null); }

/* ---------- KPIs y estadística ---------- */
/* ---------- Fase térmica del pozo (franja del indicador) ----------
   Se deduce de: calentamiento ON/OFF, error e = T − consigna, velocidad v (pendiente de los últimos 30 s, °C/min)
   y los criterios de estabilidad. Umbrales:
   - |v| > 0,05 °C/min: movimiento real (por encima del ruido de la pendiente con σ ≈ 0,003 °C).
   - banda = max(exactitud, 5 × criterio p-p) ≈ ±0,2 °C: "cerca de la consigna".
   Fases:
   - calentando : ON y e < −banda (va hacia arriba), o v > +0,05 → rojo, barrido →
   - enfriando  : e > +banda (va hacia abajo) o v < −0,05 → celeste, barrido →
   - aproximando: ON, |e| ≤ banda pero aún sin cumplir estabilidad → ámbar, pulso suave
   - estable    : ON y estable (criterio propio o del equipo) → verde, pulso lento
   - reposo     : OFF y sin movimiento → sin franja
   La velocidad del barrido es proporcional a √|v|: más rápido cuanto más rápido cambia la temperatura. */
function faseTermica(m, e) {
  const b = $('btnPozo'), pe = $('pozoEstadoTxt'), a = estado?.ajustes || {};
  const v = num(e?.velocidadCPorMin) ?? 0, err = m.temp - m.consigna;
  const banda = Math.max(a.exactitudEquipoC ?? 0.2, (a.criterioEstabilidadC ?? 0.02) * 5);
  const estable = m.calentando && (e?.establePropio || m.estableEquipo);
  let fase;
  if (estable) fase = 'estable';
  else if (m.calentando && Math.abs(err) <= banda && Math.abs(v) < 0.3) fase = 'aproximando';
  else if ((m.calentando && err < -banda) || v > 0.05) fase = 'calentando';
  else if ((m.calentando && err > banda) || v < -0.05) fase = 'enfriando';
  else fase = m.calentando ? 'aproximando' : 'reposo';
  b.dataset.fase = fase;
  b.style.setProperty('--dur', Math.min(3, Math.max(0.7, 2.5 / Math.sqrt(Math.max(Math.abs(v), 0.1)))).toFixed(2) + 's');
  const falta = Math.abs(err) > banda ? ` · faltan ${f(Math.abs(err), 1)} °C` : '';
  pe.textContent = {
    calentando: `Calentando · ${fs(v, 2)} °C/min${falta}`,
    enfriando: `Enfriando · ${fs(v, 2)} °C/min${falta}`,
    aproximando: `Aproximando · error ${fs(err, 3)} °C`,
    estable: e?.establePropio ? `Estable · ${hms(e.segundosEstable)}` : 'Estable (equipo)',
    reposo: 'Apagado'
  }[fase];
  pe.className = 'pill fase-' + fase;
}

function kpis(m, e) {
  if (m) {
    $('kTemp').textContent = f(m.temp, 3);
    $('kTempSub').textContent = '°C · ' + new Date(m.hora).toLocaleTimeString();
    $('kSp').textContent = f(m.consigna, 2);
    // Indicador "Pozo": verde con el calentamiento encendido, gris apagado.
    $('btnPozo').dataset.estado = m.calentando ? 'on' : 'off';
    $('pozoSp').textContent = num(m.consigna) !== null ? f(m.consigna, 2) + ' °C' : '';
    ponerInterruptor(m.calentando);
    faseTermica(m, e);
    $('kRef').textContent = f(m.ref, 3);
    $('kUut').textContent = f(m.uut, 2);
    $('kUutSub').textContent = num(m.rUut) !== null ? `°C · R = ${f(m.rUut, 4)} Ω` : '°C';
  }
  // Junto al indicador del pozo en la barra contraída (el indicador ya muestra consigna y estabilidad).
  if (m) $('brPozoTxt').innerHTML = `${f(m.temp, 3)} °C` + (e ? ` · p-p ${f(e.picoPico, 3)}` : '')
    + (m.calentando ? '' : ' · <span class="warn">calentamiento OFF</span>');
  if (!e) return;
  const se = e.sensor;
  if (se) {
    const k = $('kErrUut'); k.textContent = fs(se.error, 3);
    k.className = Math.abs(se.error) <= se.tolA ? 'ok' : (Math.abs(se.error) <= se.tolB ? 'warn' : 'err');
    $('kErrUutSub').textContent = `°C · media ${hms(e.ventanaS)} · clase ${se.clase}`;
    $('kRefSub').textContent = `°C · media ${f(se.mediaRef, 3)}`;
  }
  tablaSensor(se);
  const exa = estado?.ajustes?.exactitudEquipoC ?? 0.2;
  const ke = $('kError'); ke.textContent = fs(e.error, 3); ke.className = num(e.error) === null ? '' : (Math.abs(e.error) <= exa ? 'ok' : 'err');
  $('kErrorSub').textContent = `°C · tolerancia ±${exa} °C`;
  $('kVel').textContent = fs(e.velocidadCPorMin, 3);
  const pe = $('pillEstable');
  const eqEst = m ? m.estableEquipo : false;
  pe.textContent = e.establePropio ? `Estable · ${hms(e.segundosEstable)}` : (eqEst ? 'Estable (equipo)' : 'No estable');
  pe.className = 'pill ' + (e.establePropio || eqEst ? 'ok' : 'info');
  tablaEst(e);
}
function tablaEst(e) {
  $('eVentana').textContent = `Ventana: ${hms(e.ventanaS)} · n = ${e.n}`;
  const filas = [
    ['Media', f(e.media, 4) + ' °C', 'x̄ de las n lecturas de la ventana'],
    ['Consigna', f(e.consigna, 2) + ' °C', ''],
    ['Error', fs(e.error, 4) + ' °C', 'x̄ − consigna · ' + fs(e.errorRelPct, 4) + ' %'],
    ['Desviación estándar s', f(e.desvEst, 4) + ' °C', 'experimental, n − 1'],
    ['Incertidumbre tipo A', f(e.incertA, 5) + ' °C', 'u_A = s / √n'],
    ['Mínimo / máximo', f(e.min, 3) + ' / ' + f(e.max, 3) + ' °C', ''],
    ['Pico a pico', f(e.picoPico, 4) + ' °C', 'estabilidad en la ventana'],
    ['Deriva', fs(e.derivaCPorMin, 4) + ' °C/min', 'pendiente por mínimos cuadrados'],
    ['u exactitud equipo', f(e.uEquipo, 4) + ' °C', 'a / √3, rectangular'],
    ['u resolución', f(e.uResolucion, 5) + ' °C', 'r / (2√3)'],
    ['u estabilidad', f(e.uEstabilidad, 4) + ' °C', '(p-p / 2) / √3'],
    ['u combinada', f(e.uCombinada, 4) + ' °C', '√(Σ u²)'],
    ['U expandida', '±' + f(e.uExpandida, 4) + ' °C', 'k = ' + e.k],
    ['¿Error dentro de exactitud?', e.cumpleExactitud ? '<span class="si">Sí</span>' : '<span class="no">No</span>', '|error| ≤ ' + (estado?.ajustes?.exactitudEquipoC ?? '') + ' °C'],
    ['Estable (criterio propio)', e.establePropio ? `<span class="si">Sí · ${hms(e.segundosEstable)}</span>` : 'No', `p-p ≤ ${estado?.ajustes?.criterioEstabilidadC} °C durante ${estado?.ajustes?.tiempoEstableS} s`]
  ];
  $('tEst').tBodies[0].innerHTML = filas.map(r => `<tr${AYUDA_FILAS[r[0]] ? ` data-fila="${r[0]}"` : ""}><td>${r[0]}</td><td class="v">${r[1]}</td><td class="d">${r[2]}</td></tr>`).join('');
}

// IEC 60751, Pt100 α = 0,00385 (t ≥ 0 °C): R(t) = R0 (1 + A·t + B·t²)
const R_PT100 = t => 100 * (1 + 3.9083e-3 * t - 5.775e-7 * t * t);
function tablaSensor(s) {
  if (!s) { $('tSensor').tBodies[0].innerHTML = ''; return; }
  const rEsp = R_PT100(s.mediaRef), dR = s.mediaR - (s.rCable || 0) - rEsp;
  const marca = (tol, cls) => Math.abs(s.error) <= tol ? `<span class="si">cumple</span>` : `<span class="no">no cumple</span>`;
  const corr = s.rCable > 0;
  const filas = [
    ['Referencia CH1 (media)', f(s.mediaRef, 4) + ' °C', `n = ${s.n}`],
    ['PT100 CH2 (media)', f(s.mediaUut, 3) + ' °C', corr ? `corregida: R − ${f(s.rCable, 3)} Ω de cable (3 hilos)` : 'conversión del equipo, sin corrección de cable'],
    ['Error estabilizado', s.errorEstable ? '<span class="si">Sí</span>' : 'No', `p-p del error en ${estado?.ajustes?.tiempoEstableS} s: ${f(s.ppErrorReciente, 3)} °C (criterio ±${estado?.ajustes?.criterioSensorC})`],
    ['Error del PT100', fs(s.error, 4) + ' °C', 'media de (CH2 − CH1)'],
    ['Desviación estándar de e', f(s.desvEst, 4) + ' °C', `p-p ${f(s.picoPico, 3)} °C`],
    ['u_A del error', f(s.incertA, 5) + ' °C', 's / √n'],
    ['u referencia', f(s.uRef, 4) + ' °C', 'U certificado / 2'],
    ['u resolución', f(s.uResolucion, 5) + ' °C', 'dos lecturas de 0,001 °C'],
    ['U expandida del error', '±' + f(s.uExpandida, 4) + ' °C', 'k = ' + s.k],
    ['Resistencia medida CH2', f(s.mediaR, 4) + ' Ω', corr ? `menos cable ${f(s.rCable, 3)} Ω = ${f(s.mediaR - s.rCable, 4)} Ω · esperada ${f(rEsp, 4)} Ω` : `esperada Pt100 a ${f(s.mediaRef, 2)} °C: ${f(rEsp, 4)} Ω`],
    ['Diferencia de resistencia', fs(dR, 4) + ' Ω', `≈ ${fs(dR / 0.385, 2)} °C (0,385 Ω/°C)${corr ? ', ya sin el cable' : ''}`],
    ['Clase AA · ±' + f(s.tolAA, 3) + ' °C', marca(s.tolAA), '±(0,10 + 0,0017·|t|)'],
    ['Clase A · ±' + f(s.tolA, 3) + ' °C', marca(s.tolA), '±(0,15 + 0,002·|t|)'],
    ['Clase B · ±' + f(s.tolB, 3) + ' °C', marca(s.tolB), '±(0,30 + 0,005·|t|)'],
    ['Clase C · ±' + f(s.tolC, 3) + ' °C', marca(s.tolC), '±(0,60 + 0,010·|t|)'],
    ['Estándar · ±' + f(1.0 + 0.015 * Math.abs(s.mediaRef), 3) + ' °C', marca(1.0 + 0.015 * Math.abs(s.mediaRef)), '±(1,0 + 0,015·|t|) · interna Coopelesca'],
    ['Clasificación', `<b>${s.clase}</b>`, 'la mejor clase cuya tolerancia contiene el error medio']
  ];
  $('tSensor').tBodies[0].innerHTML = filas.map(r => `<tr${AYUDA_FILAS[r[0]] ? ` data-fila="${r[0]}"` : ""}><td>${r[0]}</td><td class="v">${r[1]}</td><td class="d">${r[2]}</td></tr>`).join('');
}

/* ---------- Estado general ---------- */
function aplicarEstado(s) {
  const primera = !estado;
  estado = s;
  const pc = $('pillConexion');
  pc.textContent = s.conectado ? (s.simulado ? 'Conectado · SIMULADO' : `Conectado · ${s.ajustes.puerto}`) : 'Desconectado';
  pc.className = 'pill ' + (s.conectado ? (s.simulado ? 'warn' : 'ok') : 'err');
  $('idn').textContent = s.conectado ? s.idn : 'Fluke 9143 Field Metrology Well · sin conexión';
  $('notaCortes').textContent = s.conectado ? `· cortes${s.simulado ? " (sim.)" : ""} ${s.corteSoft ?? '—'} / ${s.corteHard ?? '—'} °C` : (s.ultimoError || '');
  $('notaLimites').textContent = `Límites ${s.ajustes.consignaMinC}–${s.ajustes.consignaMaxC} °C`;
  $('archivoSesion').textContent = s.archivoSesion ? 'Registro automático: ' + s.archivoSesion : '';
  ['btnDesconectar', 'btnConsigna', 'swCalor', 'btnBarrido'].forEach(id => $(id).disabled = !s.conectado);
  $('btnConectar').disabled = false;
  $('btnDetener').disabled = !s.barrido.activo;
  preguntaTimeout(s.barrido);
  // Con una prueba en curso no se cambian las reglas: sensor, criterios ni medición y metrología.
  const enPrueba = !!s.barrido.activo;
  ['btnAjustes', ...Object.keys(CRITERIOS), 'aExactitud', 'aResolucion', 'aK', 'aURef', 'aPeriodo', 'aVentana', 'aMin', 'aMax']
    .forEach(id => $(id).disabled = enPrueba);
  $('btnAjustes').title = enPrueba ? 'No disponible durante una prueba' : '';
  if (typeof pintarFranjaTrabajo === 'function') pintarFranjaTrabajo();   // tag, sensor y ficha fijados en el motor (pueden cambiar desde otra pestaña)
  validarConsigna(); resumenBarrido();   // aplican también los límites vigentes y el estado de conexión
  const ch = s.canales || {}, hay = !!(s.conectado && ch.proceso);
  document.querySelectorAll('.sensor').forEach(el => el.hidden = !hay);
  $('sCanales').textContent = hay ? `CH1: ${ch.ch1Conv} (serie ${ch.ch1Serie}) · CH2: ${ch.ch2Conv}` : '';
  $('sCanalesBanda').textContent = !s.conectado ? '' : hay ? `Canales: CH1 ${ch.ch1Conv} (serie ${ch.ch1Serie}) · CH2 ${ch.ch2Conv}` : 'Sin electrónica de proceso: solo se mide el bloque.';
  // Aviso de la referencia: el de la configuración del 9143 y, durante la prueba, los de puntos donde CH1 se separó del bloque.
  const avR = (s.conectado && hay ? (s.barrido?.activo ? s.barrido.avisosReferencia : ch.refAvisos) : null) || [];
  $('avisoRef').hidden = !avR.length;
  // Discreto: una línea; el detalle se abre al hacer clic (se conserva abierto entre actualizaciones).
  const abiertoR = $('avisoRef').querySelector('details')?.open;
  $('avisoRef').innerHTML = avR.length ? `<details ${abiertoR ? 'open' : ''}><summary>ⓘ Revise la configuración de la sonda de referencia (CH1)${avR.length > 1 ? ` · ${avR.length} avisos` : ''}</summary><ul>${avR.map(a => `<li>${esc(a)}</li>`).join('')}</ul></details>` : '';
  $('bandaCfg').disabled = enPrueba;   // toda la banda queda en solo lectura durante la prueba
  if (primera) cargarFormularios(s.ajustes);
  if (!primera) {
    // Si la conexión cambió desde otro lado, el selector de origen se alinea con lo que está conectado.
    if (s.conectado && (s.simulado ? 'sim' : 'equipo') !== modoOrigen) aplicarModo(s.simulado ? 'sim' : 'equipo'); else estadoSim();
  }
  const antes = barridoPrevio; barridoPrevio = s.barrido;
  barrido(s.barrido);
  banner();
  // La banda se contrae al empezar una prueba (o al abrir la página con una en curso) y se vuelve a abrir al terminar.
  if (enPrueba && (primera || !antes?.activo)) vistaBanda('contraida');
  if (!enPrueba && antes?.activo) vistaBanda('abierta');
  altoBarra();
  // Fin de prueba: el barrido pasó de activo a inactivo durante esta sesión de la página.
  if (antes?.activo && !s.barrido.activo && ['terminado', 'detenido', 'error'].includes(s.barrido.fase)) informeFinal(s.barrido);
}
let barridoPrevio = null;

/* ---------- Aviso de prueba en curso ---------- */
const TITULO = document.title;
function banner() {
  const b = estado?.barrido, on = !!b?.activo;
  $('banda').classList.toggle('en-prueba', on);
  document.body.classList.toggle('en-prueba', on);
  const tr = on ? b.trabajo : estado?.trabajo, s = tr ? (on ? b.sensor : estado.sensor) : null;
  $('brSensor').innerHTML = s ? `<b>${tr.libre ? 'Prueba libre' : esc(tr.tag)}</b> ${esc(s.nombre)} · ${s.serie ? esc(s.serie) : 'sin serie'} · Pt${s.r0} · ${s.hilos} hilos · obj. ${s.claseObjetivo}` : '<b>Tag</b> sin elegir';
  if (!on) {
    document.title = TITULO; $('brTitulo').textContent = 'Sin prueba en curso';
    const r = b?.resultados?.length ? `última: ${(FASES[b.fase] || [b.fase])[0].toLowerCase()} · ${b.resultados.length} gradas` : '';
    $('bannerTxt').textContent = r; $('bannerT').textContent = ''; return;
  }
  const [fase] = FASES[b.fase] || [b.fase];
  const rampa = b.config?.modo === 'rampa';
  const pto = rampa ? 'rampa' : `grada ${Math.min(b.actual + 1, b.puntos.length)}/${b.puntos.length} (${b.puntos[b.actual] ?? '—'} °C)`;
  $('brTitulo').textContent = 'Prueba';
  $('bannerTxt').textContent = `${pto} · ${fase}${b.mensaje ? ' · ' + b.mensaje : ''}`;
  const t = b.inicio ? (Date.now() - new Date(b.inicio)) / 1000 : 0;
  // Restante estimado (escalones): ~7 min de estabilización + registro por cada grada que falta.
  const faltan = rampa ? 0 : Math.max(0, b.puntos.length - b.resultados.length);
  const eta = faltan ? ` · restan ≈ ${Math.round(faltan * (7 + (b.registroS || 120) / 60))} min` : '';
  $('bannerT').textContent = hms(t) + eta;
  document.title = `● ${fase} · ${TITULO}`;
}
setInterval(banner, 1000);
// Alturas: barra fija (encabezado, más la banda si está contraída) y gráficas que llenan el alto visible.
function altoBarra() {
  const h = document.querySelector('.barra').offsetHeight, bd = $('banda');
  const sup = h + (bd.dataset.vista === 'contraida' ? bd.offsetHeight : 0), r = document.documentElement.style;
  r.setProperty('--alto-barra', h + 'px'); r.setProperty('--alto-sup', sup + 'px');
  // Lo que hay arriba de la gráfica dentro de su columna: KPIs, cabecera, leyenda y barra de zoom.
  const cab = $('cajaTemp').getBoundingClientRect().top - $('colGraf').getBoundingClientRect().top;
  const conErr = !$('cajaErr').hidden, libre = window.innerHeight - sup - 28 - cab - 14 - (conErr ? 10 : 0);
  const hT = Math.max(240, conErr ? libre * 0.62 : libre), hE = Math.max(140, libre - hT);
  r.setProperty('--h-temp', Math.round(hT) + 'px'); r.setProperty('--h-err', Math.round(hE) + 'px');
}
window.addEventListener('resize', altoBarra);

/* ---------- Banda superior (Prueba · Pozo · Sensor) ----------
   Abierta: se configura. Al iniciar una prueba se contrae sola a una barra de estado y queda en solo lectura
   (se puede abrir para consultar). Sin prueba también se puede contraer a mano; esa preferencia se recuerda. */
function vistaBanda(v, guardar) {
  if (v === 'abierta' && !guardar && !estado?.barrido?.activo) { try { v = localStorage.getItem('pozo.banda') || v; } catch { } }
  const abierta = v === 'abierta';
  $('banda').dataset.vista = abierta ? 'abierta' : 'contraida';
  // Un solo indicador del pozo: en la sección Pozo con la banda abierta, en la barra de estado con la banda contraída.
  if (abierta) $('ranuraPozo').append($('btnPozo')); else $('brPozo').prepend($('btnPozo'));
  $('btnBanda').textContent = abierta ? '▴ Contraer' : (estado?.barrido?.activo ? '▾ Ver configuración' : '▾ Configurar');
  $('btnBanda').setAttribute('aria-expanded', abierta);
  if (guardar && !estado?.barrido?.activo) try { localStorage.setItem('pozo.banda', abierta ? 'abierta' : 'contraida'); } catch { }
  altoBarra();
}

/* ---------- Informe final (modal, PDF, sonido) ---------- */
// Aviso de fin: tres pitidos cortos y nítidos (1 kHz, tipo instrumento), fuertes pero sin sirena.
// Se repite cada 15 s, como máximo 4 veces, hasta cerrar el informe o pulsar "Silenciar".
// Al silenciar se cierra el AudioContext: cualquier pitido en curso se corta en el acto.
let audio = null, alarmaTimer = null, alarmaVeces = 0;
// Un punto que tarda en estabilizarse no detiene la prueba: la Estación solo avisa (una vez por aviso) y sigue esperando.
let avisoVisto = null, avisoCerrado = null;
function preguntaTimeout(b) {
  const d = $('dlgTimeout'), p = b && b.activo ? b.pregunta : null;
  if (!d) return;
  if (!p) { if (d.open) d.close(); avisoVisto = avisoCerrado = null; return; }
  $('toTexto').textContent = p;
  if (avisoVisto !== p) { avisoVisto = p; pitidos(); evento('warn', p); }
  if (!d.open && avisoCerrado !== p) d.showModal();
}
function pitidos() {
  try {
    if (!audio || audio.state === 'closed') audio = new (window.AudioContext || window.webkitAudioContext)();
    const ac = audio; if (ac.state === 'suspended') ac.resume();
    const t0 = ac.currentTime + 0.03;
    [0, 0.28, 0.56].forEach(dt => {
      const o = ac.createOscillator(), g = ac.createGain();
      o.type = 'triangle'; o.frequency.value = 1000;
      const t = t0 + dt;
      g.gain.setValueAtTime(0.0001, t);
      g.gain.exponentialRampToValueAtTime(0.9, t + 0.01);    // ataque rápido
      g.gain.setValueAtTime(0.9, t + 0.13);
      g.gain.exponentialRampToValueAtTime(0.0001, t + 0.18); // corte limpio
      o.connect(g).connect(ac.destination); o.start(t); o.stop(t + 0.2);
    });
  } catch { }
}
// La alarma se calla sola apenas hay alguien frente a la pantalla: al mover el mouse, tocar o pulsar una tecla.
const SENALES_PRESENCIA = ['mousemove', 'pointerdown', 'keydown', 'wheel'];
// Suena 2 veces (3 pitidos cada vez, separadas 10 s) y se calla sola.
function alarma(veces = 2) {
  detenerAlarma(); alarmaVeces = veces;
  const ciclo = () => { if (alarmaVeces-- <= 0) { detenerAlarma(); return; } pitidos(); alarmaTimer = setTimeout(ciclo, 10000); };
  ciclo();
  if ($('btnSilenciar')) $('btnSilenciar').hidden = false;
  // Pequeña espera: el movimiento que ya estaba ocurriendo al terminar la prueba no la apaga de inmediato.
  setTimeout(() => SENALES_PRESENCIA.forEach(ev => document.addEventListener(ev, detenerAlarma, { once: true, passive: true })), 800);
}
function detenerAlarma() {
  clearTimeout(alarmaTimer); alarmaTimer = null; alarmaVeces = 0;
  if (audio && audio.state !== 'closed') audio.close().catch(() => { });
  audio = null;
  SENALES_PRESENCIA.forEach(ev => document.removeEventListener(ev, detenerAlarma));
  if ($('btnSilenciar')) $('btnSilenciar').hidden = true;
}
const pitido = pitidos;
function ajusteLineal(xs, ys) {
  const n = xs.length; if (n < 2) return null;
  const mx = xs.reduce((a, b) => a + b) / n, my = ys.reduce((a, b) => a + b) / n;
  let sxy = 0, sxx = 0; xs.forEach((x, i) => { sxy += (x - mx) * (ys[i] - my); sxx += (x - mx) ** 2; });
  if (!sxx) return null;
  const b = sxy / sxx; return { a: my - b * mx, b };
}
function resumenGeneral(res) {
  const conS = res.filter(r => r.est?.sensor);
  const usarSensor = conS.length > 0;
  const pts = (usarSensor ? conS : res).map(r => ({ sp: r.consigna, t: usarSensor ? r.est.sensor.mediaRef : r.est.media, e: usarSensor ? r.est.sensor.error : r.est.error, U: usarSensor ? r.est.sensor.uExpandida : r.est.uExpandida, as: r.asentSensorS, ab: r.asentBloqueS, clase: r.est?.sensor?.clase }));
  if (!pts.length) return null;
  const es = pts.map(p => p.e), abs = es.map(Math.abs);
  const fit = ajusteLineal(pts.map(p => p.t), es);
  // Histéresis: misma consigna medida subiendo y bajando.
  const porSp = {}; pts.forEach(p => (porSp[p.sp] = porSp[p.sp] || []).push(p.e));
  const hist = Object.values(porSp).filter(v => v.length > 1).map(v => Math.max(...v) - Math.min(...v));
  const as = pts.map(p => p.as).filter(v => num(v) !== null), ab = pts.map(p => p.ab).filter(v => num(v) !== null);
  const orden = ['AA', 'A', 'B', 'C', 'Estándar', 'Fuera de clase'];
  const peor = usarSensor ? pts.map(p => p.clase).sort((a, b) => orden.indexOf(b) - orden.indexOf(a))[0] : null;
  return { usarSensor, n: pts.length, media: es.reduce((a, b) => a + b) / es.length, max: Math.max(...abs), rms: Math.sqrt(es.reduce((a, b) => a + b * b, 0) / es.length),
    fit, hist: hist.length ? Math.max(...hist) : null, Umax: Math.max(...pts.map(p => p.U)), asMed: as.length ? as.reduce((a, b) => a + b) / as.length : null,
    asMax: as.length ? Math.max(...as) : null, abMed: ab.length ? ab.reduce((a, b) => a + b) / ab.length : null, peor };
}
// Fin de prueba: suena la alarma y se abre el informe (mismo formato que en el servidor). La prueba ya quedó guardada
// en esta PC como "Sin enviar": el técnico la revisa, escribe sus observaciones y decide Enviar o Descartar.
function informeFinal(b) {
  if (b.fase === 'terminado' && b.id) {
    alarma();
    evento('ok', 'Prueba terminada: revise el informe y decida si la envía al servidor');
    abrirInforme(b.id);
    return;
  }
  // Detenida o interrumpida: la prueba está incompleta, no se puede enviar ni aprobar, así que no hay informe.
  // Solo un aviso (sin alarma larga; un pitido corto si se interrumpió por un error, porque el técnico no lo esperaba).
  if (b.fase === 'error') pitidos();
  const n = (b.resultados || []).length, total = (b.puntos || []).length, detenida = b.fase === 'detenido';
  evento('warn', `${detenida ? 'Prueba detenida' : 'Prueba interrumpida'}: ${n} de ${total} puntos registrados; no se envía al servidor.`);
  $('detTitulo').textContent = detenida ? 'Prueba detenida' : 'Prueba interrumpida';
  $('detTexto').innerHTML = `${detenida ? 'Usted detuvo la prueba.' : `La prueba se interrumpió: ${esc(b.mensaje || 'error del equipo')}.`}
    Se registraron <b>${n} de ${total}</b> punto${total === 1 ? '' : 's'}.<br>Una prueba incompleta <b>no se envía al servidor ni se puede aprobar</b>: repítala cuando esté listo.`;
  $('detDatos').innerHTML = n > 0 && b.id
    ? `Lo que alcanzó a medir quedó guardado en esta PC como <b>descartado</b>, por trazabilidad: <a class="boton" href="/api/registro/${b.id}/excel">Descargar Excel</a>`
    : 'No se completó ningún punto, así que no se guardó ninguna prueba. Las lecturas de la sesión siguen disponibles en <b>Historial</b>.';
  if (!$('dlgDetenida').open) $('dlgDetenida').showModal();
  cargarRegistro();
}
function cargarFormularios(a) {
  $('cBaudios').value = a.baudios; $('cParidad').value = a.paridad; $('cBitsDatos').value = a.bitsDatos; $('cBitsParada').value = a.bitsParada;
  $('cTerminador').value = a.terminador; $('cTimeout').value = a.timeoutMs; $('cSimulado').checked = a.simulado;
  $('aPeriodo').value = a.periodoMuestreoMs; $('aVentana').value = a.ventanaEstadisticaS; $('aCriterio').value = a.criterioEstabilidadC; $('aTiempoEst').value = a.tiempoEstableS;
  $('aExactitud').value = a.exactitudEquipoC; $('aResolucion').value = a.resolucionC; $('aK').value = a.factorK; $('aURef').value = a.incertReferenciaC; $('aCritSensor').value = a.criterioSensorC; $('aMin').value = a.consignaMinC; $('aMax').value = a.consignaMaxC;
  puertos(a.puerto);
}
async function puertos(pref) {
  const lista = await api('/api/puertos').catch(() => []);
  const sel = $('cPuerto'), actual = pref || sel.value;
  sel.innerHTML = lista.map(p => `<option>${p}</option>`).join('') || '<option value="">(sin puertos)</option>';
  if (lista.includes(actual)) sel.value = actual;
}

/* ---------- Barrido ---------- */
const FASES = { inactivo: ['Inactivo', ''], calentando: ['Iniciando', 'info'], estabilizando: ['Estabilizando', 'warn'], rampa: ['Rampa', 'info'], sensor: ['Esperando sensor', 'warn'], registrando: ['Registrando', 'info'], terminado: ['Terminado', 'ok'], detenido: ['Detenido', 'warn'], error: ['Error', 'err'] };
function barrido(b) {
  const [txt, cls] = FASES[b.fase] || [b.fase, ''];
  const pb = $('pillBarrido'); pb.textContent = txt + (b.mensaje ? ' · ' + b.mensaje : ''); pb.className = 'pill ' + cls;
  const esRampa = b.config?.modo === 'rampa';
  $('bProgreso').textContent = esRampa && b.puntos?.length ? 'Rampa continua: cada fila es un corte de estadística (la rampa no se detiene).' : '';
  // Gradas en el panel derecho: resultado (error ± U y clase) de las registradas, la actual y las pendientes.
  const ORD = ['AA', 'A', 'B', 'C', 'Estándar', 'Fuera de clase'], obj = b.sensor?.claseObjetivo;
  $('pGradas').innerHTML = (b.puntos?.length && (b.activo || b.resultados?.length)) ? b.puntos.map((p, i) => {
    const r = esRampa ? b.resultados.find(x => x.consigna === p) : b.resultados[i];
    if (r) {
      const s = r.est.sensor, ok = s ? (obj && obj !== 'NA' ? ORD.indexOf(s.clase) <= ORD.indexOf(obj) : s.clase !== 'Fuera de clase') : r.est.cumpleExactitud;
      const val = s ? `${fs(s.error, 3)} ± ${f(s.uExpandida, 3)}` : `${fs(r.est.error, 3)} ± ${f(r.est.uExpandida, 3)}`;
      return `<li title="${s ? 'Error del sensor (CH2 − CH1) ± U' : 'Error del bloque ± U'}"><span>${f(p, 2)} °C</span><span>${val}</span><span class="cl ${ok ? 'ok' : 'err'}">${s ? s.clase : ok ? 'cumple' : 'no cumple'}</span></li>`;
    }
    const act = !esRampa && b.activo && i === b.actual;
    return `<li class="${act ? 'actual' : 'pendiente'}"><span>${f(p, 2)} °C</span><span>${act ? (FASES[b.fase] || [b.fase])[0].toLowerCase() + '…' : b.activo ? 'pendiente' : 'no registrada'}</span><span></span></li>`;
  }).join('') : '';
  // La tabla "Resultados de la prueba" se quitó: las gradas están en el panel derecho y el detalle en el informe.
  if ($('tBarrido')) $('tBarrido').tBodies[0].innerHTML = (b.resultados || []).map(r => {
    const e = r.est;
    return `<tr><td>${r.indice}</td><td>${f(r.consigna, 2)}</td><td>${hms(r.segundosHastaEstable)}</td><td>${f(e.media, 4)}</td><td>${fs(e.error, 4)}</td><td>${f(e.desvEst, 4)}</td><td>${f(e.picoPico, 4)}</td><td>±${f(e.uExpandida, 3)} (${e.k})</td><td class="${e.cumpleExactitud ? 'si' : 'no'}">${e.cumpleExactitud ? 'Sí' : 'No'}</td>`
      + `<td>${f(e.sensor?.mediaRef, 3)}</td><td>${fs(e.sensor?.error, 3)}</td><td>${e.sensor?.clase ?? '—'}</td>`
      + `<td>${num(r.asentBloqueS) === null ? '—' : hms(r.asentBloqueS)}</td><td>${num(r.asentSensorS) === null ? '—' : hms(r.asentSensorS)}</td></tr>`;
  }).join('');
}
function configBarrido() {
  return {
    modo: $('bModo').value, inicio: +$('bInicio').value, fin: +$('bFin').value, paso: +$('bPaso').value, lista: $('bLista').value,
    idaYVuelta: $('bIdaVuelta').checked, criterio: $('bCriterio').value, registroS: +$('bRegistro').value, timeoutMin: +$('bTimeout').value,
    alTerminar: $('bAlTerminar').value, consignaFinal: +$('bFinal').value, velocidadCPorMin: +$('bVel').value, esperarSensor: $('bEsperarSensor').checked
  };
}
function puntosPrevios(c) {
  let p = [];
  if (c.modo === 'lista') p = c.lista.split(/[;\s]+/).filter(Boolean).map(x => +x.replace(',', '.')).filter(x => isFinite(x));
  else if (c.paso > 0) { const d = c.fin >= c.inicio ? 1 : -1; for (let v = c.inicio; d > 0 ? v <= c.fin + 1e-9 : v >= c.fin - 1e-9; v += d * c.paso) p.push(+v.toFixed(3)); if (p.length && Math.abs(p[p.length - 1] - c.fin) > 1e-6) p.push(c.fin); }
  if (c.idaYVuelta && p.length > 1) p = p.concat(p.slice(0, -1).reverse());
  return p;
}
/* ---------- Validación en vivo contra los límites de consigna ---------- */
// Límite efectivo: los de la aplicación, y nunca por encima del corte por software del equipo.
function limitesConsigna() {
  const a = estado?.ajustes || {};
  let max = a.consignaMaxC ?? 200;
  if (num(estado?.corteSoft) !== null) max = Math.min(max, estado.corteSoft - 0.01);
  return { min: a.consignaMinC ?? 30, max };
}
function errorConsigna(txt) {
  if (String(txt).trim() === '') return 'Ingrese una consigna.';
  const v = +String(txt).replace(',', '.');
  if (!isFinite(v)) return 'No es un número válido.';
  const { min, max } = limitesConsigna();
  if (v < min || v > max) return `Rango permitido: ${min} – ${+max.toFixed(2)} °C`;
  if (Math.abs(v * 100 - Math.round(v * 100)) > 1e-6) return 'Máximo 2 decimales (0,01 °C)';
  return '';
}
function validarConsigna() {
  const i = $('sConsigna'), { min, max } = limitesConsigna();
  i.min = min; i.max = max;
  const err = errorConsigna(i.value);
  i.classList.toggle('invalido', !!err);
  $('sConsignaMsg').textContent = err; $('sConsignaMsg').hidden = !err;
  $('btnConsigna').disabled = !!err || !estado?.conectado;
  if (err) desarmar($('btnConsigna'));
  return !err;
}
$('sConsigna').addEventListener('input', validarConsigna);

function resumenBarrido() {
  const modo = $('bModo').value, rampa = modo === 'rampa';
  $('bLineal').hidden = modo === 'lista'; $('bListaL').hidden = modo !== 'lista'; $('bVelL').hidden = !rampa;
  $('bPasoTxt').textContent = rampa ? 'Registrar cada (°C)' : 'Paso (°C)';
  $('bRegistroTxt').textContent = rampa ? 'Ventana por corte (s)' : 'Registro estable (s)';
  $('bFinalL').hidden = $('bAlTerminar').value !== 'consigna';
  $('bPropio').hidden = $('bCriterio').value === 'equipo';
  $('bCritSensorL').hidden = !$('bEsperarSensor').checked;
  const crit = { ambos: 'equipo + p-p', equipo: 'indicador del equipo', propio: 'p-p propio' }[$('bCriterio').value];
  const fin = { mantener: 'mantener consigna', apagar: 'apagar', consigna: `ir a ${$('bFinal').value} °C` }[$('bAlTerminar').value];
  $('bMasRes').textContent = `· estabilidad: ${crit}${$('bEsperarSensor').checked ? ' y sensor' : ''} · timeout ${$('bTimeout').value} min · al terminar: ${fin}`;
  const c = configBarrido(), p = puntosPrevios(c);
  // Puntos fuera de los límites: se marcan los campos, se avisa y no se permite iniciar.
  const { min, max } = limitesConsigna(), fuera = v => !isFinite(v) || v < min || v > max;
  const malos = [...new Set(p.filter(fuera))];
  const finalMalo = c.alTerminar === 'consigna' && fuera(c.consignaFinal);
  ['bInicio', 'bFin'].forEach(id => $(id).classList.toggle('invalido', modo !== 'lista' && fuera(+$(id).value)));
  $('bLista').classList.toggle('invalido', modo === 'lista' && malos.length > 0);
  $('bFinal').classList.toggle('invalido', finalMalo);
  const invalido = malos.length > 0 || finalMalo || !p.length;
  $('btnBarrido').disabled = invalido || !estado?.conectado || !!estado?.barrido?.activo || !estado?.trabajo;
  if (!invalido && !estado?.trabajo && !estado?.barrido?.activo) {
    $('bResumen').innerHTML = '<span class="aviso-suave">ⓘ</span> Primero prepare el tag: en <a href="#/inicio">Inicio</a> elija el tag y complete la <b>ficha del sensor</b>.';
    return;
  }
  if (invalido) {
    $('bResumen').innerHTML = !p.length ? '<span class="aviso-suave">ⓘ</span> La prueba no tiene puntos válidos.'
      : `<span class="aviso-suave">ⓘ</span> ${[...malos, ...(finalMalo ? [c.consignaFinal] : [])].join(', ')} °C fuera del rango permitido (${min} – ${+max.toFixed(2)} °C). Ajuste los valores para poder iniciar.`;
    return;
  }
  $('bTimeout').classList.toggle('alerta', c.timeoutMin < 10);
  if (c.timeoutMin < 10) { $('bResumen').innerHTML = `<b class="no">⚠ Timeout/punto de ${c.timeoutMin} min es muy corto:</b> el 9143 tarda ~7 min en estabilizar cada grada (más al enfriar). Use 15–30 min (si un punto tarda más, solo se avisa; la prueba no se detiene).`; return; }
  if (rampa) {
    const tramos = c.idaYVuelta ? 2 : 1, min = tramos * Math.abs(c.fin - c.inicio) / (c.velocidadCPorMin || 1);
    $('bResumen').textContent = c.velocidadCPorMin > 0 && c.fin !== c.inicio
      ? `Rampa ${c.inicio} → ${c.fin} °C${c.idaYVuelta ? ' → ' + c.inicio : ''} a ${c.velocidadCPorMin} °C/min · ≈7 min para estabilizar en ${c.inicio} °C + ${Math.round(min)} min de rampa. La consigna se mueve de forma continua (la aplica el 9143 con SOUR:RATE y se restaura al terminar); no hay escalones. Cada ${c.paso} °C solo se guarda un corte de estadística (ventana ${c.registroS} s), sin detener la rampa.`
      : 'Configure inicio, fin y velocidad.';
    return;
  }
  const estMin = p.length * (7 + c.registroS / 60);
  $('bResumen').textContent = p.length ? `${p.length} puntos: ${p.join(' → ')} °C · duración estimada ≈ ${Math.round(estMin)} min (≈7 min de estabilización por punto + registro)` : 'Sin puntos válidos';
}

/* ---------- Eventos ---------- */
function evento(nivel, texto, hora) {
  const li = document.createElement('li'); li.className = nivel;
  li.textContent = `${(hora ? new Date(hora) : new Date()).toLocaleTimeString()}  ${texto}`;
  const ul = $('eventos'); ul.prepend(li); while (ul.children.length > 300) ul.lastChild.remove();
}

/* ---------- Tiempo real ---------- */
function conectarStream() {
  const es = new EventSource('/api/stream');
  es.addEventListener('estado', ev => aplicarEstado(JSON.parse(ev.data)));
  es.addEventListener('aviso', ev => { const a = JSON.parse(ev.data); evento(a.nivel, a.texto, a.hora); });
  es.addEventListener('registro', ev => pintarRegistro(JSON.parse(ev.data)));
  es.addEventListener('muestra', ev => {
    const d = JSON.parse(ev.data);
    if (serie.t.length && d.m.t < serie.t[serie.t.length - 1]) limpiarSerie();   // nueva sesión
    agregar(d.m); ultimaEst = d.est; kpis(d.m, d.est); redibujar();
    if (estado) { estado.ultima = d.m; }
    $('reloj').textContent = `Sesión ${hms(d.m.t)} · ${serie.t.length} muestras`;
  });
  es.onerror = () => evento('warn', 'Conexión con el servidor interrumpida; reintentando…');
}

/* ---------- Controles ---------- */
$('btnPuertos').onclick = () => puertos();
$('btnConectar').onclick = () => accion(async () => {
  const a = { ...estado.ajustes, puerto: $('cPuerto').value, baudios: +$('cBaudios').value, paridad: $('cParidad').value, bitsDatos: +$('cBitsDatos').value,
    bitsParada: $('cBitsParada').value, terminador: $('cTerminador').value, timeoutMs: +$('cTimeout').value, simulado: $('cSimulado').checked };
  limpiarSerie();
  return api('/api/conectar', a);
});
$('btnDesconectar').onclick = () => accion(() => api('/api/desconectar', {}));
$('btnConsigna').onclick = ev => {
  const v = +$('sConsigna').value;
  if (!validarConsigna()) return;
  confirmarEnBoton(ev.currentTarget, { etiqueta: `¿${v.toFixed(2)} °C? Clic de nuevo` }, () => accion(() => api('/api/consigna', { valor: v }), `Consigna fijada en ${v.toFixed(2)} °C`));
};
$('sConsigna').addEventListener('input', () => desarmar($('btnConsigna')));
// Menú del pozo: se abre con clic en "Pozo"; se cierra con otro clic, clic afuera o Esc.
// El control del pozo vive en la banda superior. El indicador "Pozo" del encabezado abre la banda y lleva a la consigna.
function menuPozo(abrir) {
  if (abrir === false) { ['btnConsigna', 'swCalor'].forEach(id => desarmar($(id))); return; }
  vistaBanda('abierta', true);
  if (!$('sConsigna').value && estado?.ultima) $('sConsigna').value = estado.ultima.consigna;
  window.scrollTo({ top: 0, behavior: 'smooth' });
  if (!estado?.barrido?.activo) $('sConsigna').focus({ preventScroll: true });
}
$('btnPozo').onclick = () => menuPozo(true);
$('btnBanda').onclick = () => vistaBanda($('banda').dataset.vista === 'abierta' ? 'contraida' : 'abierta', true);
// Interruptor: encender pide un segundo clic (calienta el bloque); apagar es inmediato (acción segura).
// Cambia de posición apenas el equipo confirma la orden (sin esperar la siguiente muestra).
function ponerInterruptor(on) {
  const sw = $('swCalor'); on = !!on;
  if ((sw.getAttribute('aria-checked') === 'true') === on) return;
  desarmar(sw); sw.setAttribute('aria-checked', on); sw.querySelector('.sw-txt').textContent = on ? 'ON' : 'OFF';
}
async function calentamiento(on) {
  const r = await accion(() => api('/api/calentamiento', { encendido: on }), on ? 'Calentamiento encendido' : 'Calentamiento apagado');
  if (r) ponerInterruptor(on);
}
$('swCalor').onclick = ev => {
  const sw = ev.currentTarget;
  if (sw.getAttribute('aria-checked') === 'true' && !sw.dataset.armado) return calentamiento(false);
  confirmarEnBoton(sw, { etiqueta: '¿ON? Clic', detalle: 'El bloque irá a la consigna actual.' }, () => calentamiento(true));
};
// Medición y metrología (modal ⚙) y criterios de estabilidad (pestaña Prueba) van al mismo endpoint de ajustes.
const leerAjustes = () => ({ ...estado.ajustes,
  periodoMuestreoMs: +$('aPeriodo').value, ventanaEstadisticaS: +$('aVentana').value, criterioEstabilidadC: +$('aCriterio').value, tiempoEstableS: +$('aTiempoEst').value,
  exactitudEquipoC: +$('aExactitud').value, resolucionC: +$('aResolucion').value, factorK: +$('aK').value, incertReferenciaC: +$('aURef').value,
  criterioSensorC: +$('aCritSensor').value, consignaMinC: +$('aMin').value, consignaMaxC: +$('aMax').value });
$('btnAjustes').onclick = () => accion(() => api('/api/ajustes', leerAjustes()), 'Medición y metrología guardadas');
// Criterios de estabilidad: se guardan al cambiar el campo; si el valor no es válido se avisa y se restaura.
const CRITERIOS = { aCriterio: 'criterioEstabilidadC', aTiempoEst: 'tiempoEstableS', aCritSensor: 'criterioSensorC' };
Object.entries(CRITERIOS).forEach(([id, k]) => $(id).addEventListener('change', async () => {
  const r = await accion(() => api('/api/ajustes', leerAjustes()));
  if (!r && estado) $(id).value = estado.ajustes[k];
}));

/* ---------- Gestor CT: tag y sensor (vienen del servidor central) ----------
   El técnico elige la central y el tag; la Estación muestra el sensor instalado (del servidor). Si el tag no tiene sensor,
   o le faltan datos, hay que registrarlos antes: sin eso no se puede iniciar la prueba. "Prueba libre" = sensor sin tag.
   Cuando la selección está completa se fija sola como "trabajo" en el motor (/api/trabajo) y se habilita Iniciar. */
const tipoSens = s => `Pt${s.r0}`;
const sensC = s => s.rCableOhm / (s.r0 * 3.9083e-3);   // °C equivalentes a la R de cable (sensibilidad a 0 °C)
function resumenSensor(s) {
  if (!s) return '';
  const cab = s.hilos === 4 ? '4 hilos (sin corrección de cable)' : `${s.hilos} hilos · R cable ${s.rCableOhm > 0 ? `${f(s.rCableOhm, 3)} Ω (≈ ${f(sensC(s), 2)} °C)` : 'sin corrección'}`;
  return `${tipoSens(s)} · ${cab} · clase objetivo ${s.claseObjetivo}${s.serie ? ' · serie ' + esc(s.serie) : ''}`;
}
const esc = t => String(t ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const enc = encodeURIComponent;
async function ct(ruta, opc = {}) {
  const o = opc.json !== undefined ? { method: opc.method || 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(opc.json) } : {};
  const r = await fetch('/api/ct/' + ruta, o);
  const j = await r.json().catch(() => ({}));
  if (!r.ok) throw new Error(j.error || 'HTTP ' + r.status);
  return j;
}
const ROL = { owner: 'Owner', admin: 'Administrador', tecnico: 'Técnico', sin_acceso: 'Sin acceso' };
const TIPO_SENSOR = { RTD: 'RTD (termorresistencia)', TERMOPAR: 'Termopar', TRANSMISOR: 'Transmisor con sensor', CARATULA: 'Termómetro de carátula' };
const TIPO_PRUEBA = { multipunto: 'Multipunto', punto_unico: 'Punto único', histeresis: 'Histéresis' };
const MOMENTO = { as_found: 'As-found', as_left: 'As-left' };
const RESULTADO = { cumple: ['Cumple', 'ok'], no_cumple: ['No cumple', 'err'], sin_veredicto: ['Sin veredicto', ''] };
let YO = null, ctInfo = null, ctError = null, registro = [];
/* Opción C: por defecto el técnico ve solo las centrales de sus rondas en curso (misRondas). Un tag de otra central o
   fuera de ronda se prepara igual, pero "Preparar prueba" pide el motivo (queda marcado en la prueba). */
let misRondas = { en_curso: [], proximas: [] };
async function cargarMisRondas() { misRondas = await ct('mis-rondas').catch(() => ({ en_curso: [], proximas: [] })); return misRondas; }
const centralesRonda = () => [...new Set(misRondas.en_curso.map(r => r.central))];
const fechaCorta = iso => iso ? new Date(iso.length === 10 ? iso + 'T12:00:00' : iso).toLocaleDateString() : '—';

async function iniciarTrabajo() {
  ctInfo = await api('/api/ct-info').catch(() => null);
  cargarRegistro();
  try {
    YO = await ct('yo');
    $('pillServidor').textContent = `${YO.nombre} · ${ROL[YO.rol] || YO.rol}`;
    $('pillServidor').className = 'pill ' + (YO.tecnico ? 'ok' : 'err');
    ctError = YO.tecnico ? null : `Su cuenta (${YO.cuenta}) no tiene rol de técnico en el Gestor CT. Pídale a un administrador que la habilite.`;
    if (YO.tecnico) await cargarMisRondas();
  } catch (e) {
    $('pillServidor').textContent = 'Servidor no disponible'; $('pillServidor').className = 'pill err';
    ctError = 'No hay conexión con el servidor del Gestor CT. ' + e.message;
  }
  document.dispatchEvent(new Event('ct-listo'));   // las páginas (Inicio, Tags…) se redibujan con los datos del técnico
}
// La elección del tag y la ficha del sensor viven en "Preparar prueba" (preparar.js); aquí quedan los formularios del sensor.
const REV = { recibida: ['Por aprobar', 'warn'], aprobada: ['Aprobada', 'ok'], rechazada: ['Rechazada', 'err'], simulada: ['Simulada', ''] };

/* Diálogo genérico (formularios del Gestor CT) */
function dialogoCT(titulo, cuerpo, { ok = 'Guardar', alGuardar } = {}) {
  const dlg = $('dlgCT'), fm = $('dlgCTForm');
  fm.innerHTML = `<div class="tarjeta-cab"><h2>${esc(titulo)}</h2></div>${cuerpo}<div class="msg-campo" id="dlgCTErr" hidden></div>
    <div class="botones"><button value="cancelar" formnovalidate>Cancelar</button><button class="primario" value="ok">${esc(ok)}</button></div>`;
  fm.onsubmit = async ev => {
    if (ev.submitter?.value !== 'ok') return;
    ev.preventDefault();
    try { const r = await alGuardar?.(new FormData(fm), fm); if (r !== false) dlg.close(); }
    catch (e) { $('dlgCTErr').textContent = e.message; $('dlgCTErr').hidden = false; }
  };
  dlg.showModal(); return fm;
}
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
const serieTxt = s => serieValida(s?.serie) ? esc(s.serie) : '<span class="nota">sin serie</span>';
const CAMPOS_SENSOR = [
  ['Identificación', [['tipo', 'Tipo', 'sel', true], ['elemento', 'Elemento (Pt100…)'], ['fabricante', 'Fabricante (si se conoce)'], ['modelo', 'Modelo (si se conoce)'], ['serie', 'N.º de serie (si el sensor la trae)']]],
  ['Eléctrico', [['r0', 'R0 (Ω)', 'r0', true], ['hilos', 'Hilos', 'hilos', true], ['clase', 'Clase IEC 60751', 'clase', true], ['r_cable_ohm', 'R de cable a restar (Ω)', 'n'], ['cable_m', 'Largo del cable (m)', 'n']]],
  ['Dimensiones', [['diametro_vaina_mm', 'Diámetro de vaina (mm)', 'mm'], ['longitud_pulg', 'Longitud total (pulg)', 'pulg'], ['insercion_pulg', 'Long. de inserción en la funda (pulg)', 'pulg'], ['material_vaina', 'Material vaina / funda', 'mat'], ['cabezal', 'Cabezal / conexión', 'cab']]],
  ['Operación', [['rango_min', 'Rango mín. (°C)', 'n'], ['rango_max', 'Rango máx. (°C)', 'n']]]];
function campoSensor([k, et, tipo = 't', req], s) {
  const val = s?.[k] ?? (k === 'tipo' ? 'RTD' : '');
  const sel = ops => `<select name="${k}" ${req ? 'required' : ''}><option value=""></option>${ops.map(([v, t]) => `<option value="${v}" ${String(val) === String(v) ? 'selected' : ''}>${t}</option>`).join('')}</select>`;
  const ctl = tipo === 'sel' ? sel(Object.entries(TIPO_SENSOR)) : tipo === 'r0' ? sel([[100, '100 Ω (Pt100)'], [1000, '1000 Ω (Pt1000)']])
    : tipo === 'hilos' ? sel([[2, '2 hilos'], [3, '3 hilos'], [4, '4 hilos']]) : tipo === 'clase' ? sel([['AA', 'AA'], ['A', 'A'], ['B', 'B'], ['C', 'C'], ['Estándar', 'Estándar (interna, menos exigente que C)'], ['NA', 'NA (no aplica)']])
    : SUGERENCIAS[tipo] ? `<input name="${k}" list="dl-${k}" value="${esc(val)}" ${req ? 'required' : ''} maxlength="80" ${tipo === 'pulg' ? 'placeholder="0.25, 1/4 o NA"' : tipo === 'mm' ? 'placeholder="6, 6.35 o NA"' : ''}><datalist id="dl-${k}">${SUGERENCIAS[tipo].map(o => `<option value="${esc(o)}">`).join('')}</datalist>`
    : `<input name="${k}" ${tipo === 'n' ? 'inputmode="decimal"' : ''} value="${esc(val)}" ${req ? 'required' : ''} maxlength="80">`;
  return `<label class="${req ? 'obligatorio' : ''}">${et}${ctl}</label>`;
}
// plantilla: datos con los que se propone un sensor NUEVO (p. ej. los técnicos del sensor que se reemplaza).
function formSensor(s, despues, plantilla = null) {
  const base = s || plantilla;
  const fm = dialogoCT(s ? 'Editar datos del sensor' : 'Registrar sensor', `<p class="nota" style="margin:0 0 10px">Los campos con * son obligatorios. Marca, modelo y serie son opcionales: escríbalos solo si el sensor los trae. Los datos quedan en el servidor del Gestor CT y en el historial del sensor.</p>
    <div class="ct-form">${CAMPOS_SENSOR.map(([g, cs]) => `<fieldset><legend>${g}</legend>${cs.map(c => campoSensor(c, base)).join('')}</fieldset>`).join('')}
    <label class="ancho">Notas<textarea name="notas" maxlength="1000">${esc(base?.notas || '')}</textarea></label></div>`, {
    alGuardar: async fd => {
      const o = Object.fromEntries([...fd.entries()].map(([k, v]) => [k, String(v).trim()]));
      for (const k of ['r0', 'hilos', 'r_cable_ohm', 'cable_m', 'rango_min', 'rango_max']) o[k] = o[k] === '' || o[k] == null ? null : Number(o[k].replace(',', '.'));
      const r = s ? await ct('sensores/' + s.id, { method: 'PUT', json: o }) : await ct('sensores', { json: o });
      aviso('ok', s ? 'Datos del sensor actualizados.' : 'Sensor registrado.', 3500);
      await despues?.(r);
    }
  });
  const tipo = fm.querySelector('[name=tipo]');
  const rtd = () => ['r0', 'hilos', 'clase'].forEach(k => { const x = fm.querySelector(`[name=${k}]`); x.required = tipo.value === 'RTD'; x.closest('label').classList.toggle('obligatorio', tipo.value === 'RTD'); });
  tipo.onchange = rtd; rtd();
}

/* Registro local de pruebas y su envío al servidor */
const ENVIO = { sin_enviar: ['Sin enviar', 'warn'], pendiente: ['⏳ Pendiente', 'warn'], enviando: ['Enviando…', 'info'], recibida: ['✔ Enviada', 'ok'],
  rechazada: ['✖ Rechazada por el servidor', 'err'], descartada: ['Descartada', ''] };
async function cargarRegistro() { pintarRegistro(await api('/api/registro').catch(() => [])); }
// Revisión del ingeniero: se consulta en el servidor el estado actual de las pruebas ya recibidas (cada 2 min y al cambiar el registro).
let estServ = {}, revTimer = null;
function pedirRevision(ms = 500) { clearTimeout(revTimer); revTimer = setTimeout(actualizarRevision, ms); }
async function actualizarRevision() {
  const ids = registro.filter(e => e.estado === 'recibida').slice(0, 300).map(e => e.id);
  if (ids.length) { try { const ps = await ct('pruebas?limite=300&ids=' + ids.join(',')); estServ = Object.fromEntries(ps.map(p => [p.id, p])); } catch { return; } }
  pintarRegistro(registro, true);
}
setInterval(() => pedirRevision(0), 120000);
// Rechazada "pendiente de repetir": no hay una prueba posterior del mismo tag (o del mismo sensor, si fue libre) que no esté rechazada.
const claveReg = e => e.tid || 'S:' + e.sensor;
const porRepetir = () => registro.filter(e => estServ[e.id]?.estado === 'rechazada'
  && !registro.some(o => claveReg(o) === claveReg(e) && new Date(o.inicio) > new Date(e.inicio) && estServ[o.id]?.estado !== 'rechazada' && o.estado !== 'descartada'));
function pintarRegistro(lista, desdeRevision) {
  registro = lista || [];
  const sinEnviar = registro.filter(e => e.estado === 'sin_enviar'), sinLlegar = registro.filter(e => ['pendiente', 'enviando', 'rechazada'].includes(e.estado));
  const pp = $('pillPendientes');
  pp.hidden = sinEnviar.length + sinLlegar.length === 0;
  pp.textContent = [sinEnviar.length ? `${sinEnviar.length} sin enviar` : '', sinLlegar.length ? `⏳ ${sinLlegar.length} sin llegar al servidor` : ''].filter(Boolean).join(' · ');
  pp.title = sinEnviar.length ? 'Hay pruebas terminadas que el técnico todavía no revisó ni envió' : 'Pruebas enviadas que todavía no llegaron al servidor';
  pp.className = 'pill ' + (sinLlegar.some(e => e.estado === 'rechazada') ? 'err' : 'warn');
  const rep = porRepetir(), pr = $('pillRechazadas');
  pr.hidden = rep.length === 0;
  pr.textContent = `✖ ${rep.length} rechazada${rep.length > 1 ? 's' : ''}: repetir`;
  pr.title = 'El ingeniero rechazó: ' + rep.map(e => `${e.tag || 'prueba libre ' + e.sensor} (${estServ[e.id].observaciones || 'sin motivo'})`).join(' · ');
  // Filtro de "Mis pruebas": por estado del envío, o rechazadas por el ingeniero.
  // Por defecto ("Sin descartadas") se ocultan las descartadas; siguen disponibles en el filtro "Descartadas".
  const fil = $('regFiltro')?.value || '';
  // Filtro por ronda: la misma clave que la carpeta donde se guardó la prueba en esta PC (central/ronda, Fuera de ronda o Pruebas libres).
  const rondaSel = llenarRondas();
  const visibles = registro.filter(e => (!rondaSel || claveRonda(e) === rondaSel) && (!fil || (fil === 'activas' ? e.estado !== 'descartada' : fil === 'rechazada_ing' ? estServ[e.id]?.estado === 'rechazada'
    : fil === 'pendiente' ? ['pendiente', 'enviando', 'rechazada'].includes(e.estado) : e.estado === fil)));
  $('tRegistro').tBodies[0].innerHTML = visibles.slice(0, 300).map(e => {
    const [et, ec] = ENVIO[e.estado] || [e.estado, ''], [rt, rc] = RESULTADO[e.resultado] || [e.resultado, ''];
    const sv = estServ[e.id], [vt, vc] = sv ? REV[sv.estado] || [sv.estado, ''] : ['', ''], repetir = rep.includes(e);
    // Prueba corregida en el servidor (tag, sensor, clase u observaciones): se muestra lo vigente; el registro de esta PC no cambia.
    const corregida = sv && sv.rev > 0, cambioTag = corregida && sv.tid !== e.tid;
    const [rt2, rc2] = corregida ? RESULTADO[sv.resultado] || [sv.resultado, ''] : [rt, rc];
    const revision = e.estado !== 'recibida' ? '<span class="nota">—</span>' : !sv ? '<span class="nota">consultando…</span>'
      : `<span class="pill ${vc}">${vt}</span>${corregida ? ` <span class="pill">Rev. ${sv.rev}</span>` : ''}${sv.correccion_pendiente > 0 ? ' <span class="pill warn">Corrección por aprobar</span>' : ''}${repetir ? ' <b class="no">Repetir la prueba</b>' : ''}${sv.observaciones ? `<div class="nota">${esc(sv.observaciones)}${sv.revisor_nombre ? ' — ' + esc(sv.revisor_nombre) : ''}</div>` : ''}`;
    const accionPrincipal = e.estado === 'sin_enviar' ? `<button class="primario" data-informe="${e.id}">Revisar y enviar</button>` : `<button data-informe="${e.id}">Informe</button>`;
    const puedeCorregir = e.estado === 'recibida' && sv && sv.estado !== 'rechazada' && !(sv.correccion_pendiente > 0) && YO?.tecnico;
    return `<tr class="${repetir ? 'fila-rechazada' : ''}${e.estado === 'descartada' ? ' fila-descartada' : ''}"><td>${new Date(e.inicio).toLocaleString()}</td>
      <td>${cambioTag ? `<b>${esc(sv.tag_nombre || 'Libre')}</b><div class="nota">corregida · antes: ${esc(e.tag || 'libre')}</div>` : e.tag ? esc(e.tag) : '<i>Libre</i>'}${e.simulada ? ' <span class="pill">sim.</span>' : ''}</td>
      <td>${corregida && sv.sensor_modelo ? `${esc(sv.sensor_modelo)} · ${esc(sv.sensor_serie || '')}` : esc(e.sensor)}</td>
      <td>${TIPO_PRUEBA[e.tipo] || e.tipo}${e.momento ? ' · ' + MOMENTO[e.momento] : ''}</td><td><span class="pill ${rc2}">${rt2}</span>${corregida && sv.clase_objetivo ? `<div class="nota">clase ${esc(sv.clase_objetivo)}</div>` : ''}</td>
      <td><span class="pill ${ec}" title="${esc(e.error || e.motivoDescarte || (e.recibida ? 'Acuse: ' + new Date(e.recibida).toLocaleString() + ' · huella ' + e.hash : ''))}">${et}</span>${e.error ? `<div class="nota">${esc(e.error)}</div>` : ''}${e.motivoDescarte ? `<div class="nota">${esc(e.motivoDescarte)}</div>` : ''}${e.estado === 'descartada' ? `<div class="nota">${e.descarteInformado ? '✔ El ingeniero recibió el aviso' : e.errorDescarte ? 'Aviso al ingeniero: ' + esc(e.errorDescarte) : '⏳ Aviso al ingeniero pendiente'}</div>` : ''}
        ${['pendiente', 'rechazada', 'sin_enviar'].includes(e.estado) ? `<div class="acc-envio">${['pendiente', 'rechazada'].includes(e.estado) ? `<button type="button" class="enlace" data-reenviar="${e.id}">Reintentar</button>` : ''}<button type="button" class="enlace" data-descartar="${e.id}">Descartar…</button></div>` : ''}</td>
      <td>${revision}</td>
      <td class="acc"><div class="acc-btns">${accionPrincipal}<a class="boton" href="/api/registro/${e.id}/excel">Excel</a>${puedeCorregir ? `<button data-corregir="${e.id}" title="Tag equivocado, clase del sensor u observaciones">Corregir…</button>` : ''}</div></td></tr>`;
  }).join('') || `<tr><td colspan="8" class="nota">${registro.length ? 'Ninguna prueba con ese filtro.' : 'Todavía no hay pruebas guardadas en esta PC.'}</td></tr>`;
  document.dispatchEvent(new Event('ct-registro'));   // Inicio muestra el resumen de pendientes
  if (!desdeRevision && registro.some(e => e.estado === 'recibida' && !estServ[e.id])) pedirRevision();
  $('tRegistro').querySelectorAll('[data-reenviar]').forEach(b => b.onclick = () => reenviar(b.dataset.reenviar));
  $('tRegistro').querySelectorAll('[data-informe]').forEach(b => b.onclick = () => abrirInforme(b.dataset.informe));
  $('tRegistro').querySelectorAll('[data-descartar]').forEach(b => b.onclick = () => pedirDescarte(registro.find(x => x.id === b.dataset.descartar)));
  $('tRegistro').querySelectorAll('[data-corregir]').forEach(b => b.onclick = () => irA('#/preparar/corregir/' + enc(b.dataset.corregir)));
  const id = $('infEnvio').dataset.id; if (id && $('dlgFin').open) pintarEnvio(id);
}
async function reenviar(id) { await accion(() => api(`/api/registro/${id}/enviar`, {})); cargarRegistro(); }
/* Corregir una prueba ya enviada (28-11-2026): se hace en la pantalla de "Preparar prueba" (preparar.js, #/preparar/corregir/ID).
   Envío de la corrección al servidor: si el tag correcto ya tiene una prueba en la ronda, se pregunta si intercambiarlas o dejar las dos.
   Devuelve la respuesta del servidor, o false si el técnico no eligió ninguna opción. */
async function enviarCorreccionCT(id, cuerpo, destino, conflicto = null) {
  const r = await fetch(`/api/ct/pruebas/${enc(id)}/corregir`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ ...cuerpo, conflicto }) });
  const d = await r.json().catch(() => ({}));
  if (r.status === 409 && d.conflicto && !conflicto) {
    const o = d.conflicto, dest = destino || 'Ese tag';
    if (confirm(`${dest} ya tiene otra prueba en esta ronda (${new Date(o.inicio).toLocaleString()}).\n\nAceptar = INTERCAMBIAR: esa prueba pasa a ${d.tag_anterior || 'el tag actual'} (lo típico cuando se confundieron dos tags).\nCancelar = ver la otra opción.`))
      return enviarCorreccionCT(id, cuerpo, destino, 'intercambiar');
    if (confirm(`¿Dejar las dos pruebas en ${dest}?`)) return enviarCorreccionCT(id, cuerpo, destino, 'dejar');
    return false;
  }
  if (!r.ok) throw new Error(d.error || 'HTTP ' + r.status);
  return d;
}
$('pillPendientes').onclick = () => { const s = registro.find(e => e.estado === 'sin_enviar'); if (s) abrirInforme(s.id); else { $('regFiltro').value = 'pendiente'; location.hash = '#/pruebas'; pintarRegistro(registro, true); } };
$('pillRechazadas').onclick = () => { $('regFiltro').value = 'rechazada_ing'; location.hash = '#/pruebas'; pintarRegistro(registro, true); };
$('regFiltro').onchange = () => pintarRegistro(registro, true);
$('regRonda').onchange = () => pintarRegistro(registro, true);
// Clave de la ronda de una prueba guardada en esta PC (igual que su carpeta en datos\pruebas).
function claveRonda(e) { return !e.tid ? 'libres' : !e.fueraRonda && e.ronda ? `r|${e.central || ''}|${e.ronda}` : `f|${e.central || ''}`; }
function textoRonda(k) { return k === 'libres' ? 'Pruebas libres' : k.startsWith('r|') ? k.split('|').slice(2).join('|') + ` (${k.split('|')[1]})` : `Fuera de ronda (${k.slice(2) || 'sin central'})`; }
function llenarRondas() {
  const sel = $('regRonda'); if (!sel) return '';
  const actual = sel.value, cuenta = new Map();
  for (const e of registro) { const k = claveRonda(e); cuenta.set(k, (cuenta.get(k) || 0) + 1); }
  // Primero las rondas (de la más reciente), luego fuera de ronda y libres.
  const ultimo = k => Math.max(...registro.filter(e => claveRonda(e) === k).map(e => new Date(e.inicio).getTime()));
  const claves = [...cuenta.keys()].sort((a, b) => (a[0] === 'r' ? 0 : a === 'libres' ? 2 : 1) - (b[0] === 'r' ? 0 : b === 'libres' ? 2 : 1) || ultimo(b) - ultimo(a));
  sel.innerHTML = '<option value="">Todas</option>' + claves.map(k => `<option value="${esc(k)}">${esc(textoRonda(k))} · ${cuenta.get(k)}</option>`).join('');
  sel.value = cuenta.has(actual) ? actual : '';
  return sel.value;
}

/* ---------- Informe de una prueba de esta PC (formato común con el servidor) ---------- */
let infActual = null;   // { id, pq } paquete de la prueba abierta en el informe
const extraInforme = e => ({ tag: e.tag, tid: e.tid, central: e.central, descripcion: e.descripcion, tecnico: e.tecnicoNombre,
  estado: e.estado === 'recibida' ? (estServ[e.id]?.estado || e.estadoServidor || 'recibida') : e.estado,
  revisor: estServ[e.id]?.revisor_nombre, revisada: estServ[e.id]?.revisada, observaciones_ingeniero: estServ[e.id]?.observaciones,
  hash: e.estado === 'recibida' ? e.hash : null });
async function abrirInforme(id) {
  let e = registro.find(x => x.id === id);
  if (!e) { await cargarRegistro(); e = registro.find(x => x.id === id); }
  // Si el informe no se puede abrir, la alarma no debe quedar sonando (su botón vive dentro del informe).
  if (!e) { detenerAlarma(); aviso('error', 'No se encuentra esa prueba en esta PC.'); return; }
  let pq;
  try { const r = await fetch(`/api/registro/${id}/json`); if (!r.ok) throw new Error('HTTP ' + r.status); pq = await r.json(); }
  catch (er) { detenerAlarma(); aviso('error', 'No se pudo leer la prueba: ' + er.message); return; }
  infActual = { id, pq };
  $('infTitulo').textContent = `Informe · ${e.tag || 'Prueba libre'}`;
  pintarCuerpoInforme(e);
  $('infEnvio').dataset.id = id; $('infEnvio').dataset.modo = '';
  pintarEnvio(id);
  if (!$('dlgFin').open) $('dlgFin').showModal();
  $('dlgFin').scrollTop = 0;
}
function pintarCuerpoInforme(e) {
  if (!infActual) return;
  const [et, ec] = ENVIO[e.estado] || [e.estado, ''];
  $('infEstado').textContent = et; $('infEstado').className = 'pill ' + ec;
  $('infCuerpo').innerHTML = GestorCTInforme.html(infActual.pq, extraInforme(e));
}
function pintarEnvio(id) {
  const e = registro.find(x => x.id === id), d = $('infEnvio');
  if (!e) { d.className = 'envio info'; d.innerHTML = 'Guardando la prueba en esta PC…'; return; }
  // Mientras el técnico escribe sus observaciones no se redibuja el panel (perdería lo escrito).
  if (e.estado === 'sin_enviar' && d.dataset.modo === 'sin_enviar') return;
  d.dataset.modo = e.estado;
  if (infActual?.id === id) pintarCuerpoInforme(e);
  // Etiqueta del sensor: se puede imprimir apenas termina la prueba (sin esperar el envío ni la aprobación), y reimprimir después.
  const conEtiqueta = e.estado !== 'descartada' && (!e.terminacion || e.terminacion === 'completa');
  const descargas = `${conEtiqueta ? '<button type="button" id="btnInfEtiqueta" title="Imprimir la etiqueta del sensor en la impresora de etiquetas">🏷 Imprimir etiqueta</button> ' : ''}<button type="button" id="btnInfPdf">Descargar PDF</button> <a class="boton" href="/api/registro/${e.id}/excel">Descargar Excel</a>`;
  if (e.estado === 'sin_enviar') {
    d.className = 'envio decidir';
    d.innerHTML = `<b>Revise el informe antes de enviarlo.</b> La prueba ya está guardada en esta PC; todavía no se envió al servidor.
      <label class="obs-tecnico">Observaciones del técnico (opcional)<textarea id="infObs" maxlength="2000" placeholder="Condiciones de la prueba, estado del sensor, inmersión, cualquier detalle para el ingeniero…">${esc(infActual?.pq?.notas || '')}</textarea></label>
      <label class="obs-tecnico" id="infFueraL" hidden><span><b class="no">Fuera de ronda:</b> este tag no está en una ronda en curso asignada a usted. Indique el motivo (obligatorio)</span>
        <textarea id="infFuera" maxlength="500" placeholder="Reemplazo del sensor por falla, solicitud de operación…"></textarea></label>
      <div class="botones"><button type="button" class="primario" id="btnEnviarInf">Enviar al servidor</button>
        <button type="button" id="btnDescartarInf" title="No enviar esta prueba al servidor (queda en la PC como descartada)">Descartar</button> ${descargas}</div>`;
    // Prueba sin motivo que hoy queda fuera de las rondas en curso del técnico (p. ej. hecha antes de la regla): pide el motivo.
    if (e.tid && !e.fueraRonda) ct(`tags/${enc(e.tid)}/asignacion`).then(a => { if (!a.en_ronda && $('infFueraL')) $('infFueraL').hidden = false; }).catch(() => { });
    let t; $('infObs').oninput = () => { clearTimeout(t); t = setTimeout(() => { if (infActual) { infActual.pq.notas = $('infObs').value.trim() || null; pintarCuerpoInforme(e); } }, 300); };
    $('btnEnviarInf').onclick = async () => {
      const b = $('btnEnviarInf'); b.disabled = true; b.textContent = 'Enviando…';
      try {
        const pideMotivo = !$('infFueraL').hidden, motivo = $('infFuera').value.trim();
        if (pideMotivo && motivo.length < 3) throw new Error('Indique el motivo de la prueba fuera de ronda.');
        const r = await api(`/api/registro/${id}/enviar`, { observaciones: $('infObs').value.trim(), motivoFueraRonda: pideMotivo ? motivo : null });
        const i = registro.findIndex(x => x.id === id); if (i >= 0) registro[i] = r;
        if (infActual?.id === id) infActual.pq.notas = r.observaciones || null;
        d.dataset.modo = ''; pintarEnvio(id); cargarRegistro();
        if (r.estado === 'recibida') aviso('ok', '✔ Prueba enviada con éxito: el servidor confirmó que la recibió completa.', 6000);
      } catch (er) { aviso('error', er.message); b.disabled = false; b.textContent = 'Enviar al servidor'; }
    };
    $('btnDescartarInf').onclick = () => pedirDescarte(e, () => { d.dataset.modo = ''; });
  } else if (e.estado === 'enviando') { d.className = 'envio info'; d.innerHTML = '<b>Enviando la prueba al servidor…</b>'; }
  else if (e.estado === 'recibida') {
    d.className = 'envio ok';
    d.innerHTML = `<b>✔ Enviada con éxito.</b> El servidor confirmó que la recibió completa (${e.nPuntos} puntos, ${e.nMuestras} muestras, huella verificada) el ${new Date(e.recibida).toLocaleString()}
      ${e.simulada ? '<div class="nota">Prueba simulada: queda registrada como práctica y no se aprueba.</div>' : '<div class="nota">Queda pendiente de aprobación por el ingeniero.</div>'}
      <div class="botones">${descargas}${!e.tid ? ' <button type="button" id="btnAsociar">Asociar a un tag…</button>' : ''}
        <button type="button" class="primario fin-tag" id="btnFinTag">Finalizar y volver a Inicio</button></div>`;
    const ba = $('btnAsociar'); if (ba) ba.onclick = () => asociarPrueba(e);
    $('btnFinTag').onclick = () => finalizarTag(e);
  } else if (e.estado === 'pendiente') {
    d.className = 'envio warn';
    d.innerHTML = `<b>⏳ No se pudo enviar todavía.</b><div class="nota">${esc(e.error || 'El servidor no confirmó la recepción.')} La prueba está guardada en esta PC y se reintenta sola cada pocos minutos. Mientras tanto, descargue el informe como respaldo.</div>
      <div class="botones"><button type="button" id="btnReenviarInf" class="primario">Reintentar ahora</button> ${descargas}</div>`;
    $('btnReenviarInf').onclick = () => reenviar(e.id);
  } else if (e.estado === 'descartada') {
    d.className = 'envio';
    d.innerHTML = `<b>Prueba descartada</b> el ${new Date(e.descartada).toLocaleString()}: no se envió al servidor.${e.motivoDescarte ? `<div class="nota">${esc(e.motivoDescarte)}</div>` : ''}<div class="botones">${descargas}</div>`;
  } else {
    d.className = 'envio err';
    d.innerHTML = `<b>✖ El servidor rechazó la prueba.</b><div class="nota">${esc(e.error || '')}</div><div class="botones"><button type="button" id="btnReenviarInf">Reintentar</button> ${descargas} <a class="boton" href="/api/registro/${e.id}/json">JSON</a></div>`;
    $('btnReenviarInf').onclick = () => reenviar(e.id);
  }
  const bp = $('btnInfPdf'); if (bp) bp.onclick = () => infActual && GestorCTInforme.imprimir(infActual.pq, extraInforme(registro.find(x => x.id === id) || e));
  const be = $('btnInfEtiqueta'); if (be) be.onclick = () => imprimirEtiqueta(registro.find(x => x.id === id) || e);
}
/* Etiqueta (Brady M511 u otra impresora de etiquetas de Windows). La imprime la Estación, sin diálogo de Windows; no toca el pozo.
   El mismo editor sirve para cuatro casos:
   - una prueba de esta PC (informe → «Imprimir etiqueta»): nombre del tag · «Verificado el:» · fecha de la prueba;
   - cualquier tag (ficha del tag): nombre del tag · «Verificado el:» · fecha de su última prueba aprobada (vacía si no tiene);
   - cualquier sensor (ficha del sensor): su tag actual (o su serie) · «Verificado el:» · su última prueba aprobada;
   - una etiqueta libre (Mis pruebas): las líneas en blanco.
   Las tres líneas se editan, con atajos y vista previa en vivo (la dibuja la Estación: lo que se ve es lo que sale). */
const ETQ_TEXTO2 = ['Verificado el:', 'Calibrado el:', 'Probado el:', 'Instalado el:'];
const fechaEtq = iso => { if (!iso) return ''; const d = new Date(iso.length === 10 ? iso + 'T12:00:00' : iso); return isNaN(d) ? '' : `${String(d.getDate()).padStart(2, '0')}/${String(d.getMonth() + 1).padStart(2, '0')}/${d.getFullYear()}`; };
// Serie real: no vacía, ni de relleno («NA», «N/A», «NA1», «S/N», «-») ni provisional «GEN-…».
const serieValida = s => !!s && !/^(N\.?\s*\/?\s*A\.?\d*|S\s*\/?\s*N|-+|—|GEN-.*)$/i.test(String(s).trim());
// Consulta la impresora (la primera vez tarda unos segundos: el botón lo indica) y, si se pide, los valores por defecto.
async function prepararEtiqueta(boton, pedirDef) {
  const txt = boton?.textContent;
  if (boton) { boton.disabled = true; boton.textContent = '⏳ Consultando la impresora…'; }
  try { return await Promise.all([api('/api/etiqueta/estado').catch(er => ({ lista: false, mensaje: er.message })), pedirDef ? pedirDef() : null]); }
  finally { if (boton?.isConnected) { boton.disabled = false; boton.textContent = txt; } }
}
// Desde el informe de una prueba de esta PC.
async function imprimirEtiqueta(e) {
  if (!e) return;
  let est, def;
  try { [est, def] = await prepararEtiqueta($('btnInfEtiqueta'), () => api(`/api/registro/${e.id}/etiqueta`)); } catch (er) { aviso('error', er.message); return; }
  editorEtiqueta({
    est, def: { ...def, fechas: [[def.fechaPrueba, `Fecha de la prueba (${def.fechaPrueba})`]] },
    cab: `<b>${e.tag ? esc(e.tag) : 'Prueba libre'}</b> · prueba del ${new Date(e.fin || e.inicio).toLocaleString()}${e.simulada ? ' · simulada' : ''}`,
    imprimir: cuerpo => api(`/api/registro/${e.id}/etiqueta`, cuerpo)
  });
}
// Etiqueta sin prueba de por medio (ficha de un tag, de un sensor o libre).
async function etiquetaSuelta(boton, { cab, def }) {
  let est; try { [est] = await prepararEtiqueta(boton); } catch (er) { aviso('error', er.message); return; }
  editorEtiqueta({ est, cab, def: { linea1: '', linea2: '', linea3: '', marco: true, fechas: [], ...def }, imprimir: cuerpo => api('/api/etiqueta/imprimir', cuerpo) });
}
function etiquetaDeTag(boton, t, sensorActual) {
  const ult = fechaEtq(t.ultima_aprobada);
  etiquetaSuelta(boton, {
    cab: `<b>${esc(t.tag)}</b> · ${esc(t.tid)} · ${ult ? `última prueba aprobada: ${ult}` : 'sin pruebas aprobadas: escriba la fecha o use «Hoy»'}`,
    def: { linea1: t.tag, linea2: 'Verificado el:', linea3: ult, tag: t.tag, tid: t.tid, serie: serieValida(sensorActual?.serie) ? sensorActual.serie : '',
      fechas: ult ? [[ult, `Última aprobada (${ult})`]] : [] }
  });
}
function etiquetaDeSensor(boton, s, instalaciones, pruebas) {
  const inst = instalaciones.find(i => !i.hasta), serie = serieValida(s.serie) ? s.serie : '';
  const ap = (pruebas || []).filter(p => p.estado === 'aprobada').sort((a, b) => String(b.inicio).localeCompare(String(a.inicio)))[0];
  const ult = fechaEtq(ap?.inicio);
  etiquetaSuelta(boton, {
    cab: `<b>${esc(nombreSensor(s))}</b> · ${serie ? 'serie ' + esc(serie) : 'sin serie'}${inst ? ` · instalado en ${esc(inst.tag)}` : ' · libre'} · ${ult ? `última prueba aprobada: ${ult}` : 'sin pruebas aprobadas'}`,
    def: { linea1: inst?.tag || (serie ? 'S/N ' + serie : ''), linea2: 'Verificado el:', linea3: ult, tag: inst?.tag, tid: inst?.tid, serie,
      fechas: ult ? [[ult, `Última aprobada (${ult})`]] : [] }
  });
}
function etiquetaLibre(boton) {
  etiquetaSuelta(boton, { cab: 'Etiqueta libre: escriba lo que necesite (por ejemplo, para un patrón, el pozo o una caja).', def: {} });
}
$('btnEtqLibre').onclick = () => etiquetaLibre($('btnEtqLibre'));
/* El editor: vista previa en vivo, tres líneas con atajos, marco, copias y «Restablecer».
   def: { linea1, linea2, linea3, marco, tag?, tid?, serie?, fechas: [[valor, rótulo]] }; imprimir(cuerpo) hace el envío. */
function editorEtiqueta({ est, def, cab, imprimir }) {
  const cabecera = `<p class="nota" style="margin:0 0 10px">${cab}</p>`;
  if (!est.lista) {
    dialogoCT('Imprimir etiqueta', cabecera + `<p class="no" style="margin:0 0 8px">${esc(est.mensaje || 'La impresora de etiquetas no está disponible.')}</p>`, { ok: 'Cerrar', alGuardar: async () => { } });
    return;
  }
  const hoy = fechaEtq(new Date().toISOString());
  const chip = (campo, valor, rotulo) => `<button type="button" class="etq-chip" data-campo="${campo}" data-valor="${esc(valor)}">${esc(rotulo ?? valor)}</button>`;
  const chips1 = [def.tag && chip('l1', def.tag, 'Nombre del tag'), def.tid && chip('l1', def.tid, 'ID ' + def.tid),
    def.tag && def.tid && chip('l1', `${def.tag} ${def.tid}`, 'Nombre + ID'), def.serie && chip('l1', 'S/N ' + def.serie, 'Serie del sensor')].filter(Boolean).join('');
  const chips2 = ETQ_TEXTO2.map(t => chip('l2', t)).join('') + chip('l2', '', 'Sin texto');
  const fechas = (def.fechas || []).filter(([v]) => v);
  const chips3 = fechas.map(([v, r]) => chip('l3', v, r)).join('') + (fechas.some(([v]) => v === hoy) ? '' : chip('l3', hoy, `Hoy (${hoy})`)) + chip('l3', '', 'Sin fecha');
  const fm = dialogoCT('Imprimir etiqueta', cabecera + `
    <div class="etq-editor">
      <div class="etq-vista">
        <div class="etq-papel"><img id="etqImg" alt="Vista previa de la etiqueta"></div>
        <div class="etq-medida">${est.anchoMm} × ${est.altoMm} mm · ${esc(est.impresora)}</div>
        <div class="etq-aviso" id="etqAviso" hidden></div>
      </div>
      <div class="etq-campos">
        <label>Línea 1 <span class="nota">(negrita; si es larga va en dos líneas)</span>
          <input name="l1" maxlength="${est.max1}" value="${esc(def.linea1)}" autocomplete="off"></label>
        ${chips1 ? `<div class="etq-chips">${chips1}</div>` : ''}
        <label>Línea 2<input name="l2" maxlength="${est.max2}" value="${esc(def.linea2)}" autocomplete="off"></label>
        <div class="etq-chips">${chips2}</div>
        <label>Línea 3 <span class="nota">(negrita)</span><input name="l3" maxlength="${est.max3}" value="${esc(def.linea3)}" autocomplete="off"></label>
        <div class="etq-chips">${chips3}</div>
        <div class="etq-fila">
          <label class="check"><input type="checkbox" name="marco" ${def.marco ? 'checked' : ''}> Marco</label>
          <label class="etq-copias">Copias<input name="copias" type="number" min="1" max="5" value="1" required></label>
          <button type="button" class="etq-chip" id="etqRestablecer" title="Volver al texto por defecto">↺ Restablecer</button>
        </div>
      </div>
    </div>
    <p class="nota" style="margin:8px 0 0">Encienda la impresora antes de imprimir. Los cambios valen solo para esta impresión.</p>`, {
    ok: '🏷 Imprimir', alGuardar: async fd => {
      const linea = n => String(fd.get(n) ?? '');
      if (!(linea('l1') + linea('l2') + linea('l3')).trim()) throw new Error('La etiqueta está vacía: escriba al menos una línea.');
      const r = await imprimir({ copias: Math.max(1, Math.min(5, +fd.get('copias') || 1)), linea1: linea('l1'), linea2: linea('l2'), linea3: linea('l3'), marco: fd.get('marco') === 'on' });
      aviso('ok', `🏷 Etiqueta enviada a la impresora ${r.impresora}.`, 4000);
    }
  });
  // Vista previa en vivo: se redibuja al escribir (con una pausa corta) y avisa si algún texto queda con letra muy pequeña.
  let t, ctrl, url;
  const pintar = () => {
    clearTimeout(t);
    t = setTimeout(async () => {
      ctrl?.abort(); ctrl = new AbortController();
      const q = new URLSearchParams({ l1: fm.l1.value, l2: fm.l2.value, l3: fm.l3.value, marco: fm.marco.checked });
      try {
        const r = await fetch('/api/etiqueta/vista.png?' + q, { signal: ctrl.signal });
        if (!r.ok) throw new Error((await r.json().catch(() => ({}))).error || 'HTTP ' + r.status);
        if (url) URL.revokeObjectURL(url);
        url = URL.createObjectURL(await r.blob()); $('etqImg').src = url;
        const legible = r.headers.get('X-Letra-Legible') !== '0', av = $('etqAviso');
        av.hidden = legible;
        if (!legible) av.textContent = `⚠ El texto es largo: saldrá con letra muy pequeña (${r.headers.get('X-Letra-Minima')} pt). Acórtelo si puede.`;
      } catch (er) { if (er.name !== 'AbortError') { $('etqAviso').hidden = false; $('etqAviso').textContent = 'Vista previa: ' + er.message; } }
    }, 180);
  };
  fm.querySelectorAll('.etq-chip[data-campo]').forEach(c => c.onclick = () => { const i = fm[c.dataset.campo]; i.value = c.dataset.valor; i.focus(); pintar(); });
  $('etqRestablecer').onclick = () => { fm.l1.value = def.linea1; fm.l2.value = def.linea2; fm.l3.value = def.linea3; fm.marco.checked = def.marco; pintar(); };
  ['l1', 'l2', 'l3'].forEach(n => fm[n].addEventListener('input', pintar));
  fm.marco.addEventListener('change', pintar);
  $('dlgCT').addEventListener('close', () => { clearTimeout(t); ctrl?.abort(); if (url) URL.revokeObjectURL(url); }, { once: true });
  pintar();
  return fm;
}
/* Descartar una prueba que no se va a enviar: confirmación con motivo obligatorio. La prueba no se borra (queda en la PC como
   descartada) y el servidor recibe un aviso con el motivo, para que el ingeniero vea también lo que no se envió. */
const MOTIVOS_DESCARTE = ['Prueba de práctica', 'Sensor mal colocado o mal conectado', 'Falla del pozo o de la conexión', 'Se repetirá la prueba'];
function pedirDescarte(e, despues) {
  if (!e) return;
  const fm = dialogoCT('Descartar la prueba', `
    <p class="nota" style="margin:0 0 10px"><b>${e.tag ? esc(e.tag) : 'Prueba libre'}</b> · ${new Date(e.inicio).toLocaleString()} · ${TIPO_PRUEBA[e.tipo] || e.tipo}${e.simulada ? ' · simulada' : ''}</p>
    <p class="nota" style="margin:0 0 10px">La prueba <b>no se enviará</b> al servidor. No se borra: queda en esta PC como <b>descartada</b>, y el ingeniero recibe un aviso con el motivo.</p>
    <div class="ct-form">
      <fieldset class="ancho"><legend>Motivo</legend>${MOTIVOS_DESCARTE.map((m, i) => `<label class="check"><input type="radio" name="rapido" value="${esc(m)}" ${i === 0 && e.simulada ? 'checked' : ''}> ${esc(m)}</label>`).join('')}</fieldset>
      <label class="ancho">Detalle (obligatorio si no elige un motivo)<textarea name="detalle" maxlength="400" placeholder="Qué pasó y qué se va a hacer"></textarea></label>
    </div>`, {
    ok: 'Descartar la prueba', alGuardar: async fd => {
      const motivo = [fd.get('rapido'), String(fd.get('detalle') || '').trim()].filter(Boolean).join(': ');
      if (motivo.length < 3) throw new Error('Elija o escriba el motivo del descarte.');
      await api(`/api/registro/${e.id}/descartar`, { motivo });
      despues?.(); await cargarRegistro();
      aviso('warn', 'Prueba descartada: no se envió al servidor. El ingeniero verá el aviso con el motivo.', 6000);
    }
  });
}
/* Terminó con este tag: cierra el informe, libera el trabajo (el siguiente tag necesita su propia ficha) y vuelve a Inicio. */
async function finalizarTag(e) {
  $('dlgFin').close();
  const t = estado?.trabajo;
  if (t && !estado.barrido?.activo && (e.tid ? t.tid === e.tid : t.libre)) await api('/api/trabajo/quitar', {}).catch(() => { });
  location.hash = '#/inicio';
}
async function asociarPrueba(e) {
  const cs = await ct('centrales').catch(() => []);
  const fm = dialogoCT('Asociar la prueba libre a un tag', `<div class="ct-form">
      <label>Central<select name="central">${cs.map(c => `<option>${esc(c.central)}</option>`).join('')}</select></label>
      <label class="ancho">Tag<select name="tid" required></select></label>
      <label class="check ancho"><input type="checkbox" name="instalar" checked> Registrar además que este sensor quedó instalado en el tag</label></div>`, {
    ok: 'Asociar', alGuardar: async fd => {
      await ct(`pruebas/${e.id}/asociar`, { json: { tid: fd.get('tid'), instalar: fd.get('instalar') === 'on' } });
      aviso('ok', 'Prueba asociada al tag.', 3500); e.tid = fd.get('tid'); pintarEnvio(e.id);
    }
  });
  const cargar = async () => { const ts = await ct('tags?central=' + enc(fm.central.value)); fm.tid.innerHTML = ts.map(t => `<option value="${esc(t.tid)}">${esc(t.tag)}${t.descripcion ? ' · ' + esc(t.descripcion) : ''}</option>`).join(''); };
  fm.central.onchange = cargar; cargar();
}
$('btnBarrido').onclick = ev => {
  const c = configBarrido(), p = puntosPrevios(c);
  if (!p.length) return aviso('warn', 'La prueba no tiene puntos válidos.');
  const txt = c.modo === 'rampa'
    ? `Se encenderá el calentamiento, el pozo irá a ${c.inicio} °C y luego hará una rampa continua hasta ${c.fin} °C${c.idaYVuelta ? ' y de vuelta' : ''} a ${c.velocidadCPorMin} °C/min.`
    : `${estado?.trabajo ? (estado.trabajo.libre ? 'Prueba libre' : 'Tag ' + estado.trabajo.tag) + ' · ' : ''}Se encenderá el calentamiento y el pozo recorrerá ${p.length} puntos: ${p.join(' → ')} °C`;
  confirmarEnBoton(ev.currentTarget, { etiqueta: '¿Iniciar? Clic de nuevo', detalle: txt }, () => accion(() => api('/api/barrido/iniciar', c)));
};
// Detener: confirmación en un modal (un clic en Detener abre la pregunta; la opción por defecto es seguir con la prueba).
$('btnDetener').onclick = () => {
  const b = estado?.barrido; if (!b?.activo) return;
  const n = (b.resultados || []).length, total = (b.puntos || []).length;
  $('dtnTexto').innerHTML = `Van <b>${n} de ${total}</b> punto${total === 1 ? '' : 's'} registrado${total === 1 ? '' : 's'}. Una prueba detenida queda <b>incompleta</b>: no se envía al servidor ni se puede aprobar, y habrá que repetirla. La consigna queda en el último valor.`;
  $('dlgDetener').showModal(); $('btnDtnSeguir').focus();
};
$('btnDtnSeguir').onclick = () => $('dlgDetener').close();
$('btnDtnConfirmar').onclick = () => { $('dlgDetener').close(); accion(() => api('/api/barrido/detener', {})); };
$('btnCopiarImg').onclick =() => copiarImagen(imagenGraficas());
$('btnPng').onclick = () => descargarImagen(imagenGraficas());
// Cerrar el informe: si la prueba todavía no se envió, se pide confirmación (con la X y también con la tecla Esc).
function cerrarInforme() {
  const e = infActual && registro.find(x => x.id === infActual.id);
  if (e?.estado === 'sin_enviar') { $('dlgSalir').showModal(); $('btnSalirVolver').focus(); return; }
  $('dlgFin').close();
}
$('btnInfCerrar').onclick = cerrarInforme;
$('dlgFin').addEventListener('cancel', ev => { ev.preventDefault(); cerrarInforme(); });
$('btnSalirVolver').onclick = () => $('dlgSalir').close();
$('btnSalirConfirmar').onclick = () => { $('dlgSalir').close(); $('dlgFin').close(); aviso('warn', 'La prueba quedó guardada como “Sin enviar”. Puede enviarla desde “Pruebas guardadas en esta PC”.', 7000); };
$('dlgFin').addEventListener('close', () => { detenerAlarma(); $('infEnvio').dataset.modo = ''; $('infEnvio').dataset.id = ''; infActual = null; });
$('btnSilenciar').onclick = detenerAlarma;
$('btnDetOk').onclick = () => $('dlgDetenida').close();
$('btnToOk').onclick = () => $('dlgTimeout').close();
$('dlgTimeout').addEventListener('close', () => { avisoCerrado = avisoVisto; });   // cerrado (botón o Esc): no se reabre hasta el próximo aviso
// Limpiar exige dos confirmaciones (tres clics en total).
function limpiarGrafica(ev) {
  confirmarEnBoton(ev.currentTarget, { etiqueta: '¿Limpiar?', pasos: 2, detalle: 'Se inicia una sesión nueva. Los datos actuales NO se borran: quedan en "Historial".' },
    async () => { limpiarSerie(); await accion(() => api('/api/sesion/nueva', {}), 'Gráfica limpia; la sesión anterior quedó en el historial'); });
}
$('btnLimpiar').onclick = $('btnNuevaSesion').onclick = limpiarGrafica;

/* ---------- Historial de sesiones guardadas ---------- */
let hTemp = null, hErr = null;
function graficasHistorial() {
  if (hTemp) return;
  const base = { responsive: true, maintainAspectRatio: false, parsing: false, normalized: true, interaction: { mode: 'nearest', axis: 'x', intersect: false },
    plugins: { legend: { display: true, labels: { color: css('--texto2'), boxWidth: 14 } }, decimation: { enabled: true, algorithm: 'min-max' },
      tooltip: { callbacks: { title: i => 't = ' + hms(i[0].parsed.x), label: i => i.dataset.label + ': ' + i.parsed.y.toFixed(3) + ' °C' } } } };
  const l = (label, color, extra = {}) => ({ label, data: [], borderColor: color, borderWidth: 1.5, pointRadius: 0, ...extra });
  hTemp = new Chart($('hTemp'), { type: 'line', options: { ...base, scales: ejes('°C') }, data: { datasets: [
    l('Bloque', '#1f6fd1', { borderWidth: 2 }), l('Consigna', '#8a9099', { borderDash: [6, 4] }), l('Referencia CH1', '#7c3aed'), l('PT100 CH2', '#d43d7a')] } });
  hErr = new Chart($('hErr'), { type: 'line', options: { ...base, scales: ejes('error °C') }, data: { datasets: [l('Error PT100 (CH2 − CH1)', '#d43d7a')] } });
  zHist = zoomGrupo([hTemp, hErr], { rango: () => hDatos.r, aplicar: dibujarHist, barra: $('hZoom'),
    ayuda: 'Arrastre sobre la gráfica para acercar un tramo · Ctrl + rueda: acercar/alejar · doble clic: sesión completa' });
}
let hDatos = { D: [[], [], [], []], E: [], r: null }, zHist = null;
function dibujarHist() {
  const z = zHist?.z, f = a => z ? a.filter(p => p.x >= z.ini && p.x <= z.fin) : a;
  hTemp.data.datasets.forEach((d, j) => d.data = f(hDatos.D[j])); hErr.data.datasets[0].data = f(hDatos.E);
  for (const g of [hTemp, hErr]) {
    const x = g.options.scales.x;
    if (z) { x.min = z.ini; x.max = z.fin; } else if (hDatos.r) { x.min = hDatos.r.ini; x.max = hDatos.r.fin; } else { delete x.min; delete x.max; }
    g.update('none');
  }
}
/* Historial de sesiones: cada sesión dice cuándo fue, cuánto duró y qué pruebas se hicieron en ella (tag, sensor, técnico).
   Elegir una sesión en la lista la muestra de inmediato. */
let sesiones = [];
const fCorta = d => new Date(d).toLocaleString([], { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' });
async function abrirHistorial() {
  sesiones = await api('/api/sesiones').catch(() => []);
  $('hSesion').innerHTML = sesiones.map(s => {
    const dur = (new Date(s.modificado) - new Date(s.inicio)) / 1000, tags = [...new Set(s.pruebas.map(p => p.tag || 'prueba libre'))];
    return `<option value="${s.nombre}">${fCorta(s.inicio)} · ${hms(Math.max(0, dur))}${s.simulado ? ' · simulado' : ''}${s.actual ? ' · ACTUAL' : ''} · ${s.pruebas.length
      ? `${s.pruebas.length} prueba${s.pruebas.length > 1 ? 's' : ''}: ${tags.slice(0, 2).join(', ')}${tags.length > 2 ? '…' : ''}` : 'sin pruebas'}</option>`;
  }).join('') || '<option value="">(no hay sesiones guardadas)</option>';
  $('dlgHist').showModal(); graficasHistorial();
  if (sesiones.length) cargarHistorial();
}
function pintarPruebasSesion(s) {
  const box = $('hPruebas');
  if (!s?.pruebas.length) { box.innerHTML = '<p class="nota">En esta sesión no se hizo ninguna prueba: son solo datos del pozo (monitoreo, ajustes o calentamiento).</p>'; return; }
  box.innerHTML = `<div class="tabla-scroll"><table class="tabla compacta"><thead><tr><th>Hora</th><th>Tag</th><th>Sensor</th><th>Técnico</th><th>Tipo</th><th>Resultado</th><th>Estado</th><th></th></tr></thead><tbody>
    ${s.pruebas.map(p => { const [rt, rc] = RESULTADO[p.resultado] || [p.resultado, ''], [et, ec] = ENVIO[p.estado] || [p.estado, ''];
      return `<tr><td>${new Date(p.inicio).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })}${p.fin ? '–' + new Date(p.fin).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' }) : ''}</td>
        <td>${p.tag ? `<b class="mono">${esc(p.tag)}</b>${p.central ? ` · ${esc(p.central)}` : ''}` : '<i>Prueba libre</i>'}</td><td>${esc(p.sensor)}</td><td>${esc(p.tecnicoNombre || '—')}</td>
        <td>${TIPO_PRUEBA[p.tipo] || p.tipo}</td><td><span class="pill ${rc}">${rt}</span></td><td><span class="pill ${ec}">${et}</span></td>
        <td><button data-hinf="${p.id}">Informe</button></td></tr>`; }).join('')}</tbody></table></div>`;
  box.querySelectorAll('[data-hinf]').forEach(b => b.onclick = () => abrirInforme(b.dataset.hinf));
}
async function cargarHistorial() {
  const nom = $('hSesion').value; if (!nom) return;
  pintarPruebasSesion(sesiones.find(s => s.nombre === nom));
  $('hDescargar').href = '/api/sesiones/' + encodeURIComponent(nom); $('hDescargar').download = nom;
  const txt = await (await fetch('/api/sesiones/' + encodeURIComponent(nom))).text();
  const filas = txt.replace(/^﻿/, '').trim().split(/\r?\n/), cab = filas.shift().split(';');
  const ix = n => cab.indexOf(n), v = (c, i) => { if (i < 0 || c[i] === undefined || c[i] === '') return null; const x = parseFloat(c[i]); return isFinite(x) ? x : null; };
  const [iT, iTemp, iSp, iRef, iUut] = ['t_s', 'temp_C', 'consigna_C', 'ref_C', 'uut_C'].map(ix);
  const D = [[], [], [], []], E = [];
  for (const f of filas) {
    const c = f.split(';'), t = v(c, iT); if (t === null) continue;
    [iTemp, iSp, iRef, iUut].forEach((k, j) => { const y = v(c, k); if (y !== null) D[j].push({ x: t, y }); });
    const r = v(c, iRef), u = v(c, iUut); if (r !== null && u !== null) E.push({ x: t, y: u - r });
  }
  const xs = D.flat().map(p => p.x);
  hDatos = { D, E, r: xs.length ? { ini: Math.min(...xs), fin: Math.max(...xs) } : null };
  zHist.fijar(null);
  $('hErr').parentElement.hidden = !E.length;
  const tt = D[0].map(p => p.y), dur = D[0].length ? D[0][D[0].length - 1].x - D[0][0].x : 0;
  $('hResumen').textContent = `${filas.length} muestras · duración ${hms(dur)}` + (tt.length ? ` · bloque ${Math.min(...tt).toFixed(3)} – ${Math.max(...tt).toFixed(3)} °C` : '')
    + (E.length ? ` · error PT100 medio ${fs(E.reduce((a, p) => a + p.y, 0) / E.length, 3)} °C` : '');
}
$('btnHistorial').onclick = abrirHistorial;
$('hSesion').onchange = cargarHistorial;
$('btnHistCerrar').onclick = () => $('dlgHist').close();
$('gVentanaPer').oninput = redibujar;
$('btnPausa').onclick = () => { pausa = !pausa; $('btnPausa').textContent = pausa ? 'Reanudar' : 'Pausar'; if (!pausa) redibujar(); };
['gBanda', 'gAuto'].forEach(id => $(id).onchange = redibujar);
$('gVentana').onchange = () => zVivo.fijar(null);   // elegir una ventana quita el zoom
['bModo', 'bInicio', 'bFin', 'bPaso', 'bLista', 'bIdaVuelta', 'bRegistro', 'bAlTerminar', 'bVel', 'bFinal', 'bTimeout', 'bCriterio', 'bEsperarSensor'].forEach(id => $(id).addEventListener('input', resumenBarrido));

/* ---------- Simulador ---------- */
const SIM = { sAce: 'aceleracion', sAmb: 'ambienteC', sCal: 'calentamientoMaxCMin', sEnf: 'enfriamientoCMin', sRuB: 'ruidoBloqueC',
  sRefOff: 'refOffsetC', sRefInm: 'refInmersionPct', sRefTau: 'refTauS', sR0: 'uutR0', sAlfa: 'uutAlfaPct', sRCab: 'uutRCable',
  sUTau: 'uutTauS', sHist: 'uutHisteresisC', sUInm: 'uutInmersionPct' };
let simCfg = null;
function llenarSim(c) {
  simCfg = c;
  for (const [id, k] of Object.entries(SIM)) $(id).value = c[k];
  $('sFallaAbierto').checked = c.fallaSensorAbierto; $('sFallaCom').checked = c.fallaComunicacion; $('sRefI90').checked = !!c.referenciaI90;
  $('sPreset').value = ['real', 'ideal', 'claseA', 'claseB', 'fuera'].includes(c.preset) ? c.preset : 'personalizado';
  notaSim(); estadoSim();
}
function leerSim() {
  const c = { ...simCfg };
  for (const [id, k] of Object.entries(SIM)) c[k] = +$(id).value;
  c.fallaSensorAbierto = $('sFallaAbierto').checked; c.fallaComunicacion = $('sFallaCom').checked; c.referenciaI90 = $('sRefI90').checked;
  c.preset = $('sPreset').value;
  return c;
}
// Error esperado CH2 − CH1 según el modelo (estado estacionario), para saber qué debería medir la aplicación.
function errorModelo(c, t) {
  const A = 3.9083e-3, B = -5.775e-7;
  const tu = t - c.uutInmersionPct / 100 * (t - c.ambienteC);
  const R = c.uutR0 * (1 + A * (1 + c.uutAlfaPct / 100) * tu + B * tu * tu) + c.uutRCable;
  const tEq = (-A + Math.sqrt(A * A - 4 * B * (1 - R / 100))) / (2 * B);
  const tRef = t + c.refOffsetC - c.refInmersionPct / 100 * (t - c.ambienteC);
  return { uut: tEq - tRef, ref: tRef - t, R };
}
function notaSim() {
  const c = leerSim();
  const p = [50, 100, 150].map(t => { const e = errorModelo(c, t); return `${t} °C: CH2−CH1 ${fs(e.uut, 2)} °C (ref ${fs(e.ref, 2)})`; });
  $('sNota').textContent = 'Error esperado en estado estable · ' + p.join(' · ') + (c.uutRCable > 0 ? ` · con "R cable CH2 a restar" = ${c.uutRCable} Ω se elimina el efecto del cable.` : '');
}
/* ---------- Origen de los datos: equipo real o simulación (excluyentes) ---------- */
let modoOrigen = (() => { try { return localStorage.getItem('pozo.modo') || 'equipo'; } catch { return 'equipo'; } })();
function aplicarModo(m) {
  modoOrigen = m;
  try { localStorage.setItem('pozo.modo', m); } catch { }
  $('cSimulado').checked = m === 'sim';
  $('mEquipo').setAttribute('aria-selected', m === 'equipo'); $('mSim').setAttribute('aria-selected', m === 'sim');
  $('selFuente').value = m;
  $('panelCom').hidden = m === 'sim';
  $('panelSim').hidden = m !== 'sim';
  $('dlgOrigenTitulo').textContent = m === 'sim' ? 'Configuración · Simulador' : 'Configuración · Equipo 9143 (RS-232)';
  estadoSim();
}
// Configuración técnica de la fuente elegida, en un modal (no bloquea la gráfica).
$('btnConfigFuente').onclick = () => { menuPozo(false); if (modoOrigen === 'equipo') puertos(); $('dlgOrigen').showModal(); };
$('btnOrigenCerrar').onclick = () => $('dlgOrigen').close();
['cPuerto', 'cBaudios', 'cParidad'].forEach(id => $(id).addEventListener('change', () => estadoSim()));
function cambiarModo(m, btn) {
  if (m === modoOrigen) return;
  if (estado?.barrido?.activo) return aviso('warn', 'Hay una prueba en curso. Deténgala antes de cambiar el origen de datos.');
  // Con el origen conectado no se puede cambiar de pestaña: primero hay que detener o desconectar.
  if (estado?.conectado) return aviso('warn', estado.simulado
    ? 'La simulación está en marcha. Deténgala primero para pasar a Equipo.'
    : 'El equipo está conectado. Desconéctelo primero para pasar a Simulación.');
  aplicarModo(m);
}
// Selector de fuente: solo muestra la fuente activa; con una fuente conectada queda bloqueado.
$('selFuente').onchange = ev => { const m = ev.target.value; cambiarModo(m); ev.target.value = modoOrigen; };
$('mEquipo').onclick = ev => cambiarModo('equipo', ev.currentTarget);
$('mSim').onclick = ev => cambiarModo('sim', ev.currentTarget);
$('estadoCon').addEventListener('click', e => e.preventDefault());   // es un indicador: no pliega la sección
// Un solo botón que alterna: Conectar ⇄ Desconectar (equipo) o Iniciar ⇄ Detener simulación.
// Detener la simulación pregunta dos veces (tres clics); desconectar el equipo es directo.
$('btnOrigenConectar').onclick = ev => {
  if (!estado?.conectado) return $('btnConectar').click();
  if (!estado.simulado) return $('btnDesconectar').click();
  confirmarEnBoton(ev.currentTarget, { etiqueta: '¿Detener?', pasos: 2, detalle: 'Se detiene la simulación (los datos quedan en el Historial).' }, () => $('btnDesconectar').click());
};
function estadoSim() {
  const con = !!estado?.conectado;
  if (!con) $('btnPozo').dataset.fase = '';   // sin fuente: sin franja (la fase la fija faseTermica con cada muestra)
  // Indicador de estado (no es un botón): LED + título + detalle.
  // Con conexión activa, la otra pestaña queda bloqueada (atenuada).
  $('mEquipo').classList.toggle('bloqueada', con && modoOrigen !== 'equipo');
  $('mSim').classList.toggle('bloqueada', con && modoOrigen !== 'sim');
  $('selFuente').disabled = con;
  const a = estado?.ajustes || {}, err = !con && estado?.ultimoError;
  $('estadoCon').dataset.estado = con ? (estado.simulado ? 'sim' : 'equipo') : (err ? 'error' : 'off');
  $('ecTitulo').textContent = con ? (estado.simulado ? 'Simulación en marcha' : 'Conectado al equipo') : (err ? 'Sin conexión' : modoOrigen === 'sim' ? 'Simulación detenida' : 'Desconectado');
  $('estadoCon').dataset.ayudaTitulo = $('ecTitulo').textContent;
  $('estadoCon').dataset.ayudaTexto = con
    ? (estado.simulado ? `escenario ${$('sPreset').selectedOptions[0]?.text || ''} · ×${simCfg?.aceleracion ?? 1}` : `${a.puerto} · ${a.baudios} bps · ${estado.idn}`)
    : (err ? estado.ultimoError : modoOrigen === 'sim' ? 'Presione "Iniciar simulación"' : 'Elija el puerto y presione "Conectar"');
  // Resumen de la fuente en el menú y marca "SIM" en el indicador del pozo.
  const esc = $('sPreset').selectedOptions[0]?.text || '';
  $('fuenteResumen').textContent = modoOrigen === 'sim'
    ? `Escenario: ${esc} · tiempo térmico ×${simCfg?.aceleracion ?? 1}`
    : (con ? `${a.puerto} · ${a.baudios} bps · ${estado.idn}` : `${$('cPuerto').value || a.puerto || 'sin puerto'} · ${$('cBaudios').value} bps · ${$('cParidad').value === 'None' ? '8N1' : $('cParidad').value}`);
  $('selFuente').title = con ? `Para cambiar de fuente, ${estado.simulado ? 'detenga la simulación' : 'desconecte el equipo'}` : '';
  $('pozoFuente').textContent = modoOrigen === 'sim' ? 'SIM' : '';
  if (!con) { $('pillEstable').textContent = 'Sin conexión'; $('pillEstable').className = 'pill'; $('pozoSp').textContent = ''; $('btnPozo').dataset.estado = 'off'; ponerInterruptor(false); $('pozoEstadoTxt').textContent = 'Sin fuente conectada'; $('pozoEstadoTxt').className = 'pill'; }
  const bc = $('btnOrigenConectar');
  if (!bc.dataset.armado) {
    bc.innerHTML = con ? (modoOrigen === 'sim' ? '■ Detener simulación' : '■ Desconectar') : (modoOrigen === 'sim' ? '▶ Iniciar simulación' : '▶ Conectar');
    bc.className = con ? 'detener' : 'primario';
  }
  altoBarra();
}

/* ---------- Confirmación visible de "Aplicar" ---------- */
let simPendiente = false;
function avisoAplicar(tipo, texto) {
  const a = $('sEstadoAplicar'); a.hidden = !texto; a.className = 'aviso-aplicar ' + tipo; a.textContent = texto || '';
  $('btnSimAplicar').classList.toggle('pendiente', tipo === 'pendiente');
}
function marcarPendiente() { simPendiente = true; avisoAplicar('pendiente', '● Cambios sin aplicar: presione Aplicar para que el simulador los use.'); }
function confirmarAplicado(txt) {
  simPendiente = false;
  avisoAplicar('ok', `✓ ${txt} · ${new Date().toLocaleTimeString()}${estado?.conectado && estado.simulado ? ' · el simulador ya los está usando' : ' · se usarán al iniciar la simulación'}`);
  const b = $('btnSimAplicar'); b.textContent = '✓ Aplicado'; setTimeout(() => { b.textContent = 'Aplicar'; }, 2000);
}
$('sPreset').onchange = async () => {
  const p = $('sPreset').value; if (p === 'personalizado') return marcarPendiente();
  try { llenarSim(await api('/api/simulador?preset=' + p, leerSim())); confirmarAplicado('Escenario "' + $('sPreset').selectedOptions[0].text + '" aplicado'); evento('ok', 'Escenario de simulación: ' + $('sPreset').selectedOptions[0].text); }
  catch (e) { avisoAplicar('err', '✗ ' + e.message); evento('error', e.message); }
};
Object.keys(SIM).concat(['sFallaAbierto', 'sFallaCom']).forEach(id => $(id).addEventListener('input', () => {
  if (id !== 'sAce' && id !== 'sAmb' && !id.startsWith('sFalla')) $('sPreset').value = 'personalizado';
  notaSim(); if (!id.startsWith('sFalla')) marcarPendiente();
}));
$('btnSimAplicar').onclick = async () => {
  const c = leerSim();
  try { llenarSim(await api('/api/simulador', c)); confirmarAplicado('Cambios aplicados'); evento('ok', 'Simulador actualizado'); }
  catch (e) { avisoAplicar('err', '✗ No se aplicó: ' + e.message); evento('error', e.message); }
};
// Las fallas se aplican al instante al marcarlas.
['sFallaAbierto', 'sFallaCom'].forEach(id => $(id).addEventListener('change', () => $('btnSimAplicar').click()));
$('btnSimReiniciar').onclick = ev => confirmarEnBoton(ev.currentTarget, { etiqueta: '¿Reiniciar? Clic de nuevo', detalle: 'El pozo simulado vuelve a ambiente, se detiene cualquier prueba y se abre una sesión nueva.' },
  () => { limpiarSerie(); accion(() => api('/api/simulador/reiniciar', {})); });
api('/api/simulador').then(llenarSim).catch(() => { });


vistaBanda('abierta');   // estado inicial de la banda (respeta si el usuario la dejó contraída)

/* ---------- Ayuda flotante ---------- */
// [id del control] → [título, explicación]. Se aplica a la etiqueta que lo contiene (o al indicador / botón).
const AYUDA = {
  cPuerto: ['Puerto serie', 'Puerto COM del adaptador USB-RS232 conectado al 9143 (en esta PC: COM6).'],
  cBaudios: ['Velocidad (bps)', 'Debe coincidir con la configurada en el pozo (SETUP > COMM). Probado: 9600.'],
  cParidad: ['Paridad', 'Bit de control de errores de cada byte. El 9143 usa None (sin paridad).'],
  cBitsDatos: ['Bits de datos', 'Bits por carácter. El 9143 usa 8.'],
  cBitsParada: ['Bits de parada', 'Marcan el fin de cada carácter. El 9143 usa 1 (One).'],
  cTerminador: ['Terminador', 'Caracteres que cierran cada comando enviado. El 9143 espera CR+LF.'],
  cTimeout: ['Timeout de comunicación', 'Tiempo máximo que se espera la respuesta a un comando antes de declararlo sin respuesta.'],
  mEquipo: ['Equipo 9143', 'Trabaja con el pozo físico por el puerto serie RS-232. Sus parámetros se configuran con ⚙.'],
  mSim: ['Simulador', 'Trabaja sin el equipo: un modelo del pozo, la referencia y el PT100 responde los mismos comandos. Sus parámetros se configuran con ⚙.'],
  btnOrigenConectar: ['Conectar / Iniciar simulación', 'Abre la conexión con la fuente elegida y empieza a muestrear.'],
  btnConfigFuente: ['Configurar el pozo', 'Configuración técnica de la fuente elegida (puerto serie del equipo, o modelo y fallas del simulador) y datos de medición y metrología: exactitud, resolución, k, U de la referencia CH1, muestreo, ventana y límites de consigna.'],
  btnSimAplicar: ['Aplicar', 'Envía los parámetros al simulador. Se confirma con un mensaje verde debajo del botón; si hay cambios sin aplicar, el aviso aparece en naranja.'],
  pillEstable: ['Estabilidad del bloque', 'Indicador (no es un botón). "Estable · m:ss": el bloque cumple el criterio propio (pico a pico ≤ criterio durante el tiempo estable, con la consigna sin cambios y cerca de ella); muestra cuánto lleva estable. "Estable (equipo)": solo el indicador interno del 9143 lo da por estable. "No estable": todavía se está moviendo o está lejos de la consigna. El criterio se ajusta en Adquisición y metrología.'],
  pillConexion: ['Conexión', 'Indicador del origen de datos: equipo (puerto) o simulación.'],
  reloj: ['Sesión', 'Tiempo transcurrido desde el inicio de la sesión actual y cantidad de muestras registradas.'],
  btnPozo: ['Pozo', 'Luz verde: calentamiento encendido. Franja inferior = fase térmica: roja que avanza = calentando; celeste que avanza = enfriando (más rápida cuanto más rápido cambia); ámbar pulsando = llegando a la consigna; verde pulsando lento = estable. Sin franja: apagado y en reposo. "SIM": fuente simulada. Clic: abre la sección Pozo de la banda (fuente, conexión, consigna y calentamiento).'],
  btnBanda: ['Banda de configuración', 'Contrae o abre la banda con Prueba, Pozo y Sensor. Al iniciar una prueba se contrae sola a una barra de estado y la configuración queda en solo lectura.'],
  sConsigna: ['Consigna', 'Temperatura objetivo del bloque. Cualquier valor dentro de los límites, resolución 0,01 °C.'],
  swCalor: ['Interruptor de calentamiento', 'ON (verde): el pozo regula hacia la consigna. OFF (gris): sin control, se enfría solo. Encender pide un segundo clic; apagar es inmediato.'],
  bModo: ['Modo de la prueba', 'Escalones lineales: inicio, fin y paso. Lista: puntos arbitrarios (44; 62; 89). Rampa continua: la consigna avanza sin escalones a velocidad constante.'],
  bInicio: ['Inicio', 'Primer punto de la prueba o temperatura donde arranca la rampa.'],
  bFin: ['Fin', 'Último punto de la prueba o temperatura donde termina la rampa.'],
  bPaso: ['Paso / Registrar cada', 'Escalones: distancia entre gradas. Rampa: cada cuántos °C se guarda un corte de estadística (la rampa no se detiene).'],
  bVel: ['Velocidad de rampa', '°C por minuto a la que el 9143 mueve la consigna (SOUR:RATE). Al enfriar, el pozo puede no alcanzar velocidades altas.'],
  bLista: ['Lista de puntos', 'Consignas separadas por punto y coma, en el orden en que se recorren.'],
  bIdaVuelta: ['Ida y vuelta', 'Recorre los puntos subiendo y luego bajando. La diferencia entre ambos sentidos es la histéresis.'],
  bEsperarSensor: ['Esperar al sensor', 'Además del bloque, espera a que el error CH2 − CH1 se mantenga dentro de ±criterio del sensor antes de registrar la grada.'],
  bCriterio: ['Criterio de estabilidad del bloque', 'Equipo: indicador interno del 9143. Propio: pico a pico ≤ criterio durante el tiempo estable. Ambos: los dos a la vez (recomendado).'],
  bRegistro: ['Registro / ventana por corte', 'Escalones: segundos que se registran una vez estable para calcular la estadística de la grada. Rampa: ventana de datos de cada corte.'],
  bTimeout: ['Timeout por punto', 'Tiempo MÁXIMO que se espera a que una grada se estabilice. Si se supera, la prueba se detiene con error para no quedar esperando indefinidamente. El 9143 tarda ~7 min por grada: use 15–30 min.'],
  bAlTerminar: ['Al terminar', 'Qué hace el pozo cuando termina la prueba: mantener la última consigna, apagar el calentamiento o ir a una consigna final.'],
  aPeriodo: ['Periodo de muestreo', 'Cada cuántos milisegundos se lee el pozo. 2000 ms = una lectura cada 2 s.'],
  aVentana: ['Ventana estadística', 'Segundos de datos recientes con los que se calculan media, s, error e incertidumbre en vivo.'],
  aCriterio: ['Criterio de estabilidad del bloque', 'Variación pico a pico máxima (°C) para considerar estable el bloque.'],
  aTiempoEst: ['Tiempo estable', 'Segundos que el bloque (y el sensor) deben cumplir el criterio de forma continua.'],
  aExactitud: ['Exactitud del equipo', 'Exactitud de la indicación del 9143 según especificación (±0,2 °C). Se usa como incertidumbre rectangular.'],
  aResolucion: ['Resolución', 'Menor cambio que muestra la lectura (0,001 °C).'],
  aK: ['Factor de cobertura k', 'Multiplica la incertidumbre combinada para obtener U. k = 2 ≈ 95 % de confianza.'],
  aURef: ['Incertidumbre de la referencia', 'U (k = 2) del termómetro de referencia según su certificado de calibración.'],
  pSensor: ['Sensor bajo prueba', 'Perfil del sensor conectado en CH2: tipo (Pt100/Pt1000), conexión, R de cable y clase objetivo. No se puede cambiar durante una prueba.'],
  btnSensores: ['Administrar sensores', 'Crear, editar, duplicar o eliminar perfiles de sensor. Se guardan en datos\sensores.json.'],
  sfTipo: ['Tipo', 'Curva IEC 60751 (α = 0,00385). Pt100: R0 = 100 Ω. Pt1000: R0 = 1000 Ω; la temperatura se calcula siempre desde la resistencia medida.'],
  sfHilos: ['Conexión', '2 hilos: se suman los dos conductores. 3 hilos: queda un conductor sin compensar. 4 hilos: el cable no influye.'],
  sfRCable: ['R de cable a restar', 'Resistencia que se resta a la medición de CH2 antes de convertir a temperatura. En un Pt100, 0,39 Ω ≈ 1 °C.'],
  sfClase: ['Clase objetivo', 'Clase IEC 60751 que el sensor debería cumplir. El informe indica si cada grada y la prueba completa la cumplen.'],
  sfSerie: ['N.º de serie / tag', 'Identificación del sensor; aparece en el informe y en el CSV de resultados.'],
  aCritSensor: ['Criterio del sensor', 'Banda ± (°C) en la que debe mantenerse el error CH2 − CH1 para considerar estabilizado el sensor. También define el Δt de asentamiento.'],
  aMin: ['Consigna mínima', 'Límite inferior permitido por la aplicación (seguridad).'],
  aMax: ['Consigna máxima', 'Límite superior permitido por la aplicación (seguridad). Nunca puede superar el corte del equipo.'],
  kTemp: ['Temperatura del bloque', 'Lectura del sensor de control interno del 9143 (SOUR:SENS:DATA?).'],
  kSp: ['Consigna', 'Temperatura objetivo actual. En una rampa, la consigna efectiva en ese instante.'],
  kError: ['Error del bloque', 'Media de la ventana − consigna. Verde si está dentro de la exactitud del equipo.'],
  kVel: ['Velocidad', 'Pendiente de la temperatura en los últimos 30 s (°C/min). Cerca de 0 = estable.'],
  kPp: ['Estabilidad pico a pico', 'Máximo − mínimo de la temperatura en la ventana estadística.'],
  kU: ['Incertidumbre expandida U', 'k · u_c: intervalo donde se espera el valor verdadero con ~95 % de confianza.'],
  kRef: ['Referencia CH1', 'Termómetro patrón conectado al canal 1 del pozo (CALC1:DATA?). Es el valor "verdadero" de la comparación.'],
  kUut: ['PT100 bajo prueba CH2', 'Sensor que se está evaluando (CALC2:DATA?), corregido por cable si se configuró. Debajo, su resistencia medida.'],
  kErrUut: ['Error del PT100', 'Media de (CH2 − CH1) en la ventana: cuánto se desvía el sensor de la referencia. Color según la clase IEC 60751.'],
  gVentana: ['Ventana de la gráfica', 'Cuánto tiempo hacia atrás se muestra. Personalizada: escriba los minutos.'],
  gBanda: ['Banda ± exactitud', 'Muestra la consigna ± exactitud del equipo como franja verde.'],
  gAuto: ['Eje Y automático', 'Ajusta la escala vertical a los datos visibles.'],
  btnPausa: ['Pausar', 'Congela la gráfica para analizarla; los datos se siguen registrando.'],
  btnCopiarImg: ['Copiar imagen', 'Copia las gráficas al portapapeles, como un pantallazo, para pegarlas en un correo o informe.'],
  btnPng: ['PNG', 'Descarga las gráficas como archivo de imagen.'],
  btnHistorial: ['Historial', 'Ver los datos de cualquier sesión o prueba anterior, aunque se haya limpiado la gráfica.'],
  btnLimpiar: ['Limpiar gráfica', 'Inicia una sesión nueva (pide confirmación dos veces). No borra datos: la sesión anterior queda en el Historial.'],
  sPreset: ['Escenario de simulación', 'Conjuntos de parámetros listos. "Como el equipo real" reproduce lo medido el 16/11: ≈0,88 Ω de cable sin compensar (3 hilos) y referencia CH1 con pérdida por inmersión (≈1,9 °C baja a 100 °C).'],
  sAce: ['Aceleración térmica', 'Hace que el pozo y los sensores evolucionen N veces más rápido (×10: una grada de ~7 min tarda ~40 s). La rampa SOUR:RATE y el muestreo siguen en tiempo real.'],
  sAmb: ['Temperatura ambiente', 'Temperatura del laboratorio: hacia donde se enfría el pozo apagado y contra la que actúan los errores de inmersión.'],
  sCal: ['Calentamiento máximo', 'Velocidad máxima a la que el pozo puede subir (°C/min) con el calefactor al 100 %.'],
  sEnf: ['Enfriamiento natural', 'Pérdida de calor: °C/min por cada °C sobre el ambiente. Limita qué tan rápido puede bajar.'],
  sRuB: ['Ruido del bloque', 'Desviación estándar de la lectura del sensor de control.'],
  sRefOff: ['Offset de la referencia', 'Error fijo de la referencia CH1 (°C). 0 = referencia perfecta.'],
  sRefInm: ['Inmersión de la referencia', 'Pérdida por inmersión insuficiente: la referencia lee pct % de (T − ambiente) por debajo. El caso real (≈1,9 °C bajo a 100 °C) es ≈2,5 %.'],
  sRefTau: ['τ de la referencia', 'Constante de tiempo: cuánto tarda en seguir los cambios del bloque (63 % del cambio).'],
  sR0: ['R0 del PT100', 'Resistencia a 0 °C. Un Pt100 ideal tiene 100,000 Ω; cada 0,0385 Ω de diferencia ≈ 0,1 °C de error fijo.'],
  sAlfa: ['Desviación de α', 'Error de pendiente respecto de α = 0,00385 (%). Produce un error que crece con la temperatura.'],
  sRCab: ['Resistencia de cable', 'Resistencia de un cable no compensado (PT100 a 3 hilos). 0,385 Ω ≈ +1 °C constante. Corríjalo luego con "R cable CH2 a restar".'],
  sUTau: ['τ del PT100', 'Constante de tiempo del sensor bajo prueba: define el Δt de asentamiento del error.'],
  sHist: ['Histéresis', 'Diferencia de lectura subiendo vs bajando a la misma temperatura. Se aprecia en pruebas de ida y vuelta.'],
  sUInm: ['Inmersión del PT100', 'Pérdida por inmersión del sensor bajo prueba (pct % de T − ambiente).'],
  sFallaAbierto: ['Falla: sensor abierto', 'Simula el PT100 desconectado: CH2 entrega una lectura fuera de rango.'],
  sFallaCom: ['Falla: sin comunicación', 'Simula cable desconectado: el pozo deja de responder (timeouts).'],
  btnSimReiniciar: ['Reiniciar a ambiente', 'Pone el pozo simulado a temperatura ambiente, apagado, y abre una sesión nueva. Útil para repetir una prueba desde cero.'],
};
const AYUDA_FILAS = {
  'Media': 'Promedio de las n lecturas del bloque en la ventana.',
  'Error': 'Media − consigna. Cuánto se aparta el bloque del valor pedido.',
  'Desviación estándar s': 'Dispersión de las lecturas (n − 1). Mide el ruido o la inestabilidad.',
  'Incertidumbre tipo A': 'u_A = s/√n: incertidumbre de la media por la dispersión estadística.',
  'Pico a pico': 'Máximo − mínimo en la ventana: estabilidad del bloque.',
  'Deriva': 'Pendiente por mínimos cuadrados (°C/min): tendencia de la temperatura.',
  'u exactitud equipo': 'Contribución de la exactitud del 9143: a/√3 (distribución rectangular).',
  'u resolución': 'Contribución de la resolución de la lectura: r/(2√3).',
  'u estabilidad': 'Contribución de la variación en la ventana: (p-p/2)/√3.',
  'u combinada': 'Raíz de la suma de los cuadrados de todas las contribuciones (GUM).',
  'U expandida': 'u combinada × k. Intervalo de ~95 % de confianza con k = 2.',
  'Error del PT100': 'Media de (CH2 − CH1): desviación del sensor bajo prueba respecto de la referencia.',
  'Error estabilizado': 'Si el error CH2 − CH1 ya dejó de cambiar (dentro de ±criterio del sensor).',
  'Clasificación': 'Mejor clase cuya tolerancia contiene el error medido: IEC 60751 (AA, A, B, C) o, después de C, la clase Estándar de Coopelesca ±(1,0 + 0,015·|t|).',
  'Diferencia de resistencia': 'R medida − R esperada de un Pt100 ideal a la temperatura de la referencia. 0,385 Ω ≈ 1 °C.'
};
(function iniciarAyuda() {
  for (const [id, txt] of Object.entries(AYUDA)) {
    const el = $(id); if (!el) continue;
    const destino = el.closest('label') || el.closest('.kpi') || el;
    destino.dataset.ayuda = id;
  }
  const caja = $('ayuda');
  let actual = null;
  const mostrar = (el, ev) => {
    let t, d;
    if (el.dataset.ayuda && AYUDA[el.dataset.ayuda]) [t, d] = AYUDA[el.dataset.ayuda];
    else if (el.dataset.ayudaTexto) { t = el.dataset.ayudaTitulo; d = el.dataset.ayudaTexto; }
    else if (el.dataset.fila) { t = el.dataset.fila; d = AYUDA_FILAS[el.dataset.fila]; }
    if (!d) return;
    caja.innerHTML = `<b></b><span></span>`; caja.firstChild.textContent = t; caja.lastChild.textContent = d;
    caja.hidden = false; mover(ev);
  };
  const mover = ev => {
    const w = caja.offsetWidth, h = caja.offsetHeight;
    let x = ev.clientX + 14, y = ev.clientY + 16;
    if (x + w > innerWidth - 8) x = ev.clientX - w - 14;
    if (y + h > innerHeight - 8) y = ev.clientY - h - 12;
    caja.style.left = Math.max(8, x) + 'px'; caja.style.top = Math.max(8, y) + 'px';
  };
  document.addEventListener('mouseover', ev => {
    const el = ev.target.closest('[data-ayuda], [data-fila], [data-ayuda-texto]');
    if (el === actual) return; actual = el;
    if (el) mostrar(el, ev); else caja.hidden = true;
  });
  document.addEventListener('mousemove', ev => { if (!caja.hidden) mover(ev); });
  document.addEventListener('mousedown', () => { caja.hidden = true; actual = null; });
})();

/* ---------- Inicio ---------- */
(async () => {
  altoBarra();
  const s = await api('/api/estado'); aplicarEstado(s);
  aplicarModo(s.conectado ? (s.simulado ? 'sim' : 'equipo') : modoOrigen);
  const ms = await api('/api/muestras'); ms.forEach(agregar); redibujar();
  if (s.ultima) $('sConsigna').value = s.ultima.consigna;
  const e = await api('/api/estadistica').catch(() => null); if (e) kpis(s.ultima, e);
  resumenBarrido();
  conectarStream();
  iniciarTrabajo();
})();

/* ---------- Visor de fotos: clic en una foto para verla grande (Preparar prueba, ficha de la prueba en curso e informes) ----------
   Pasar con ← → o las flechas de los lados; «100 %» (o clic en la foto) para verla a tamaño real y recorrerla; Esc, ✕ o clic
   fuera de la foto para cerrar. No sale de la página: las fotos nuevas todavía no están guardadas en ningún lado. */
const visorFotos = { lista: [], i: 0 };
function abrirVisorFotos(lista, i = 0) {
  if (!lista.length) return;
  let dlg = $('dlgFoto');
  if (!dlg) {
    dlg = document.createElement('dialog'); dlg.id = 'dlgFoto'; dlg.className = 'visor-foto';
    dlg.innerHTML = `<div class="vf-barra"><span id="vfTxt"></span><span class="crece"></span>
        <button type="button" id="vfZoom" title="Ver a tamaño real (también con clic en la foto)">100 %</button>
        <button type="button" id="vfCerrar" title="Cerrar (Esc)" aria-label="Cerrar">✕</button></div>
      <button type="button" class="vf-nav vf-ant" id="vfAnt" title="Foto anterior (←)" aria-label="Foto anterior">‹</button>
      <div class="vf-marco" id="vfMarco"><img id="vfImg" alt=""></div>
      <button type="button" class="vf-nav vf-sig" id="vfSig" title="Foto siguiente (→)" aria-label="Foto siguiente">›</button>`;
    document.body.append(dlg);
    const zoom = on => { $('vfMarco').classList.toggle('real', on ?? !$('vfMarco').classList.contains('real')); $('vfZoom').textContent = $('vfMarco').classList.contains('real') ? 'Ajustar' : '100 %'; };
    $('vfZoom').onclick = () => zoom();
    $('vfImg').onclick = ev => { ev.stopPropagation(); zoom(); };
    $('vfCerrar').onclick = () => dlg.close();
    $('vfAnt').onclick = () => mostrarFotoVisor(visorFotos.i - 1);
    $('vfSig').onclick = () => mostrarFotoVisor(visorFotos.i + 1);
    $('vfMarco').onclick = ev => { if (ev.target === $('vfMarco')) dlg.close(); };   // clic fuera de la foto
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
  $('vfImg').src = f.src; $('vfImg').alt = f.alt || '';
  $('vfTxt').textContent = `${f.alt || 'Foto'}${n > 1 ? ` · ${visorFotos.i + 1} de ${n}` : ''}`;
  $('vfAnt').hidden = $('vfSig').hidden = n < 2;
  $('vfMarco').scrollTo(0, 0);
}
// Cualquier foto de una galería (.fotos) o de la ficha de un informe (.ict-fotos): se abre en el visor con las demás de su grupo.
document.addEventListener('click', ev => {
  const img = ev.target.closest?.('.fotos img, .ict-fotos img'); if (!img || img.id === 'vfImg') return;
  ev.preventDefault(); ev.stopPropagation();   // las fotos de una prueba guardada venían en un enlace a otra pestaña
  const grupo = [...img.closest('.fotos, .ict-fotos').querySelectorAll('img')];
  abrirVisorFotos(grupo.map(x => ({ src: x.currentSrc || x.src, alt: x.alt })), grupo.indexOf(img));
}, true);
