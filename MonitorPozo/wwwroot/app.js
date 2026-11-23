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
const tolB = t => 0.3 + 0.005 * Math.abs(t);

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
    const exa = estado?.ajustes?.exactitudEquipoC ?? 0.2, banda = $('gBanda').checked;
    const T = [], S = [], Su = [], In = [], E = [], R = [], U = [], D = [], Bp = [], Bm = [];
    for (let i = i0; i < i1; i++) {
      const x = serie.t[i];
      if (serie.ref[i] !== null) R.push({ x, y: serie.ref[i] });
      if (serie.uut[i] !== null) U.push({ x, y: serie.uut[i] });
      if (serie.ref[i] !== null && serie.uut[i] !== null) {
        D.push({ x, y: serie.uut[i] - serie.ref[i] });
        Bp.push({ x, y: tolB(serie.ref[i]) }); Bm.push({ x, y: -tolB(serie.ref[i]) });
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
  // Con una prueba en curso no se cambian las reglas: sensor, criterios ni medición y metrología.
  const enPrueba = !!s.barrido.activo;
  ['pSensor', 'btnSensGuardar', 'btnAjustes', ...Object.keys(CRITERIOS), 'aExactitud', 'aResolucion', 'aK', 'aURef', 'aPeriodo', 'aVentana', 'aMin', 'aMax']
    .forEach(id => $(id).disabled = enPrueba);
  $('btnAjustes').title = $('btnSensGuardar').title = enPrueba ? 'No disponible durante una prueba' : '';
  if (s.sensor && s.sensor.id !== catSens.activo) cargarSensores();   // cambiado desde otra pestaña o equipo
  validarConsigna(); resumenBarrido();   // aplican también los límites vigentes y el estado de conexión
  const ch = s.canales || {}, hay = !!(s.conectado && ch.proceso);
  document.querySelectorAll('.sensor').forEach(el => el.hidden = !hay);
  $('sCanales').textContent = hay ? `CH1: ${ch.ch1Conv} (serie ${ch.ch1Serie}) · CH2: ${ch.ch2Conv}` : '';
  $('sCanalesBanda').textContent = !s.conectado ? '' : hay ? `Canales: CH1 ${ch.ch1Conv} (serie ${ch.ch1Serie}) · CH2 ${ch.ch2Conv}` : 'Sin electrónica de proceso: solo se mide el bloque.';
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
  const s = on ? b.sensor : catSens.perfiles.find(p => p.id === catSens.activo);
  $('brSensor').innerHTML = s ? `<b>Sensor</b> ${esc(s.nombre)} · Pt${s.r0} · ${s.hilos} hilos · obj. ${s.claseObjetivo}` : '<b>Sensor</b> —';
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
function alarma(veces = 4) {
  detenerAlarma(); alarmaVeces = veces;
  const ciclo = () => { if (alarmaVeces-- <= 0) return; pitidos(); alarmaTimer = setTimeout(ciclo, 15000); };
  ciclo();
}
function detenerAlarma() {
  clearTimeout(alarmaTimer); alarmaTimer = null; alarmaVeces = 0;
  if (audio && audio.state !== 'closed') audio.close().catch(() => { });
  audio = null;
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
  const orden = ['AA', 'A', 'B', 'C', 'Fuera de clase'];
  const peor = usarSensor ? pts.map(p => p.clase).sort((a, b) => orden.indexOf(b) - orden.indexOf(a))[0] : null;
  return { usarSensor, n: pts.length, media: es.reduce((a, b) => a + b) / es.length, max: Math.max(...abs), rms: Math.sqrt(es.reduce((a, b) => a + b * b, 0) / es.length),
    fit, hist: hist.length ? Math.max(...hist) : null, Umax: Math.max(...pts.map(p => p.U)), asMed: as.length ? as.reduce((a, b) => a + b) / as.length : null,
    asMax: as.length ? Math.max(...as) : null, abMed: ab.length ? ab.reduce((a, b) => a + b) / ab.length : null, peor };
}
function informeFinal(b) {
  alarma();
  const r = resumenGeneral(b.resultados || []);
  const modo = b.config?.modo === 'rampa' ? 'Prueba en rampa continua' : b.config?.modo === 'lista' ? 'Prueba por lista de puntos' : 'Prueba por escalones';
  const sen = b.sensor, ORD = ['AA', 'A', 'B', 'C', 'Fuera de clase'];
  $('infTitulo').textContent = `${modo} · ${b.fase === 'terminado' ? 'terminado' : b.fase === 'detenido' ? 'detenido por el usuario' : 'interrumpido'}`;
  const [txt, cls] = FASES[b.fase] || [b.fase, '']; $('infEstado').textContent = txt; $('infEstado').className = 'pill ' + cls;
  const dur = b.inicio && b.fin ? (new Date(b.fin) - new Date(b.inicio)) / 1000 : 0;
  $('infSub').textContent = `${estado?.idn || ''} · ${b.inicio ? new Date(b.inicio).toLocaleString() : ''} → ${b.fin ? new Date(b.fin).toLocaleTimeString() : ''} (duración ${hms(dur)}) · `
    + `puntos ${(b.puntos || []).join(' → ')} °C · ${b.mensaje || ''}`;
  $('infSensor').innerHTML = sen ? `<b>Sensor:</b> ${esc(sen.nombre)}${sen.serie ? ' · serie ' + esc(sen.serie) : ''} · ${resumenSensor({ ...sen, serie: '' })}${sen.notas ? ' · ' + esc(sen.notas) : ''}` : '';
  const k =(t, v, s, c = '') => `<div class="kpi"><span>${t}</span><b class="${c}">${v}</b><small>${s}</small></div>`;
  $('infKpis').innerHTML = r ? [
    k(r.usarSensor ? 'Error medio PT100' : 'Error medio del bloque', fs(r.media, 3), '°C · media de las gradas'),
    k('Error máximo', '±' + f(r.max, 3), '°C · |e| mayor', r.usarSensor && r.peor === 'Fuera de clase' ? 'err' : ''),
    k('Error RMS', f(r.rms, 3), '°C'),
    k('Ajuste e = a + b·t', r.fit ? `${fs(r.fit.a, 3)} ${r.fit.b >= 0 ? '+' : '−'} ${Math.abs(r.fit.b).toFixed(5)}·t` : '—', 'a en °C · b en °C/°C'),
    k('Histéresis máx.', r.hist === null ? '—' : f(r.hist, 3), r.hist === null ? 'sin ida y vuelta' : '°C · subida vs bajada'),
    k('U expandida máx.', '±' + f(r.Umax, 3), '°C'),
    ...(r.usarSensor ? [k('Δt asentamiento sensor', r.asMed === null ? '—' : hms(r.asMed), `media · máx ${r.asMax === null ? '—' : hms(r.asMax)}`), k('Peor clase IEC 60751', r.peor || '—', 'en todas las gradas', r.peor === 'Fuera de clase' ? 'err' : 'ok'),
      ...(sen && r.peor ? [(ok => k(`Clase objetivo ${sen.claseObjetivo}`, ok ? 'CUMPLE' : 'NO CUMPLE', ok ? 'todas las gradas dentro de la clase' : `peor grada: ${r.peor}`, ok ? 'ok' : 'err'))(ORD.indexOf(r.peor) <= ORD.indexOf(sen.claseObjetivo))] : [])] : []),
    k('Δt asentamiento bloque', r.abMed === null ? '—' : hms(r.abMed), 'media')
  ].join('') : '<div class="nota">No se completó ninguna grada.</div>';
  const res = b.resultados || [];
  $('infTabla').innerHTML = `<thead><tr><th>#</th><th>Consigna</th><th>Bloque x̄</th><th>Error bloque</th><th>s</th><th>Ref CH1</th><th>PT100</th><th>Error PT100</th><th>U (k)</th><th>Clase</th><th>Δt bloque</th><th>Δt sensor</th></tr></thead><tbody>`
    + res.map(x => { const e = x.est, s = e.sensor; return `<tr><td>${x.indice}</td><td>${f(x.consigna, 2)}</td><td>${f(e.media, 3)}</td><td>${fs(e.error, 3)}</td><td>${f(e.desvEst, 4)}</td>`
      + `<td>${f(s?.mediaRef, 3)}</td><td>${f(s?.mediaUut, 3)}</td><td>${fs(s?.error, 3)}</td><td>±${f(s ? s.uExpandida : e.uExpandida, 3)} (${e.k})</td><td>${s?.clase ?? '—'}</td>`
      + `<td>${num(x.asentBloqueS) === null ? '—' : hms(x.asentBloqueS)}</td><td>${num(x.asentSensorS) === null ? '—' : hms(x.asentSensorS)}</td></tr>`; }).join('') + '</tbody>';
  const a = estado?.ajustes || {};
  $('infNota').innerHTML = `Error de cada grada = media de (CH2 − CH1) durante el registro, después de que el bloque${b.config?.esperarSensor ? ' y el error del sensor' : ''} se estabilizaron. `
    + `Δt de asentamiento = tiempo desde el cambio de consigna hasta que la señal entra y ya no sale de ±${a.criterioEstabilidadC} °C (bloque) o ±${a.criterioSensorC} °C (error del sensor) alrededor de su valor final. `
    + `${sen?.rCableOhm > 0 ? `Sensor corregido por ${sen.rCableOhm} Ω de cable (${sen.hilos} hilos). ` : ''}U de la referencia ±${a.incertReferenciaC} °C (k=2). Tolerancias IEC 60751.`;
  $('infImg').src = imagenGraficas(`${modo} · ${new Date().toLocaleString()}`).toDataURL('image/png');
  if (!$('dlgFin').open) $('dlgFin').showModal();
  evento(b.fase === 'terminado' ? 'ok' : 'warn', 'Informe de la prueba listo');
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
  const ORD = ['AA', 'A', 'B', 'C', 'Fuera de clase'], obj = b.sensor?.claseObjetivo;
  $('pGradas').innerHTML = (b.puntos?.length && (b.activo || b.resultados?.length)) ? b.puntos.map((p, i) => {
    const r = esRampa ? b.resultados.find(x => x.consigna === p) : b.resultados[i];
    if (r) {
      const s = r.est.sensor, ok = s ? (obj ? ORD.indexOf(s.clase) <= ORD.indexOf(obj) : s.clase !== 'Fuera de clase') : r.est.cumpleExactitud;
      const val = s ? `${fs(s.error, 3)} ± ${f(s.uExpandida, 3)}` : `${fs(r.est.error, 3)} ± ${f(r.est.uExpandida, 3)}`;
      return `<li title="${s ? 'Error del sensor (CH2 − CH1) ± U' : 'Error del bloque ± U'}"><span>${f(p, 2)} °C</span><span>${val}</span><span class="cl ${ok ? 'ok' : 'err'}">${s ? s.clase : ok ? 'cumple' : 'no cumple'}</span></li>`;
    }
    const act = !esRampa && b.activo && i === b.actual;
    return `<li class="${act ? 'actual' : 'pendiente'}"><span>${f(p, 2)} °C</span><span>${act ? (FASES[b.fase] || [b.fase])[0].toLowerCase() + '…' : b.activo ? 'pendiente' : 'no registrada'}</span><span></span></li>`;
  }).join('') : '';
  $('tBarrido').tBodies[0].innerHTML = (b.resultados || []).map(r => {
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
  $('btnBarrido').disabled = invalido || !estado?.conectado || !!estado?.barrido?.activo;
  if (invalido) {
    $('bResumen').innerHTML = !p.length ? '<span class="aviso-suave">ⓘ</span> La prueba no tiene puntos válidos.'
      : `<span class="aviso-suave">ⓘ</span> ${[...malos, ...(finalMalo ? [c.consignaFinal] : [])].join(', ')} °C fuera del rango permitido (${min} – ${+max.toFixed(2)} °C). Ajuste los valores para poder iniciar.`;
    return;
  }
  $('bTimeout').classList.toggle('alerta', c.timeoutMin < 10);
  if (c.timeoutMin < 10) { $('bResumen').innerHTML = `<b class="no">⚠ Timeout/punto de ${c.timeoutMin} min es muy corto:</b> el 9143 tarda ~7 min en estabilizar cada grada (más al enfriar). Use 15–30 min o la prueba se detendrá con error.`; return; }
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

/* ---------- Sensores bajo prueba ---------- */
let catSens = { activo: '', perfiles: [] }, sensEdit = null;
const tipoSens = s => `Pt${s.r0}`;
const sensC = s => s.rCableOhm / (s.r0 * 3.9083e-3);   // °C equivalentes a la R de cable (sensibilidad a 0 °C)
function resumenSensor(s) {
  if (!s) return '';
  const cab = s.hilos === 4 ? '4 hilos (sin corrección de cable)' : `${s.hilos} hilos · R cable ${s.rCableOhm > 0 ? `${f(s.rCableOhm, 3)} Ω (≈ ${f(sensC(s), 2)} °C)` : 'sin corrección'}`;
  return `${tipoSens(s)} · ${cab} · clase objetivo ${s.claseObjetivo}${s.serie ? ' · serie ' + esc(s.serie) : ''}`;
}
const esc = t => String(t ?? '').replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
function pintarSensores() {
  const op = catSens.perfiles.map(p => `<option value="${esc(p.id)}">${esc(p.nombre)}${p.serie ? ' · ' + esc(p.serie) : ''}</option>`).join('');
  $('pSensor').innerHTML = op; $('pSensor').value = catSens.activo;
  const s = catSens.perfiles.find(p => p.id === catSens.activo);
  // Ficha del sensor en la banda: lista corta de datos (el texto corrido queda para el informe).
  $('pSensorKv').innerHTML = s ? [['Tipo', `Pt${s.r0} · IEC 60751`], ['Conexión', `${s.hilos} hilos`],
    ['R de cable', s.hilos === 4 ? 'no aplica' : s.rCableOhm > 0 ? `${f(s.rCableOhm, 3)} Ω (≈ ${f(sensC(s), 2)} °C)` : 'sin corrección'],
    ['Clase objetivo', s.claseObjetivo], ...(s.serie ? [['Serie / tag', esc(s.serie)]] : [])].map(([k, v]) => `<dt>${k}</dt><dd>${v}</dd>`).join('') : '';
  $('pSensorRes').innerHTML = s && s.hilos === 3 && !(s.rCableOhm > 0) ? '<span class="aviso-suave">ⓘ</span> 3 hilos sin R de cable: el error incluirá la resistencia del cable no compensado.' : '';
}
async function cargarSensores() { catSens = await api('/api/sensores').catch(() => catSens); pintarSensores(); }
async function guardarCatalogo(c, ok) {
  const r = await accion(() => api('/api/sensores', c), ok);
  if (r) { catSens = r; pintarSensores(); }
  return r;
}
$('pSensor').onchange = async () => {
  const s = catSens.perfiles.find(p => p.id === $('pSensor').value);
  if (!await guardarCatalogo({ ...catSens, activo: $('pSensor').value }, `Sensor en prueba: ${s?.nombre}`)) pintarSensores();
};
// Modal de administración: se edita una copia; nada cambia hasta "Guardar y usar".
function abrirSensores() {
  sensEdit = JSON.parse(JSON.stringify(catSens));
  llenarListaSens(catSens.activo); $('dlgSensores').showModal();
}
function llenarListaSens(sel) {
  $('sfLista').innerHTML = sensEdit.perfiles.map(p => `<option value="${esc(p.id)}">${esc(p.nombre)}${p.id === catSens.activo ? ' (en uso)' : ''}</option>`).join('');
  $('sfLista').value = sel ?? sensEdit.perfiles[0]?.id; formSens();
}
const perfilSel = () => sensEdit.perfiles.find(p => p.id === $('sfLista').value);
function formSens() {
  const p = perfilSel(); if (!p) return;
  $('sfNombre').value = p.nombre; $('sfSerie').value = p.serie; $('sfTipo').value = String(p.r0); $('sfHilos').value = String(p.hilos);
  $('sfClase').value = p.claseObjetivo; $('sfRCable').value = p.rCableOhm; $('sfNotas').value = p.notas; notaCable();
  $('btnSensBorrar').disabled = sensEdit.perfiles.length < 2; $('sfMsg').hidden = true;
}
function leerFormSens() {
  const p = perfilSel(); if (!p) return;
  Object.assign(p, { nombre: $('sfNombre').value.trim(), serie: $('sfSerie').value.trim(), r0: +$('sfTipo').value, hilos: +$('sfHilos').value,
    claseObjetivo: $('sfClase').value, rCableOhm: +$('sfRCable').value || 0, notas: $('sfNotas').value.trim() });
  $('sfLista').selectedOptions[0].textContent = (p.nombre || '(sin nombre)') + (p.id === catSens.activo ? ' (en uso)' : '');
}
function notaCable() {
  const h = +$('sfHilos').value, r0 = +$('sfTipo').value, r = +$('sfRCable').value || 0;
  $('sfRCable').disabled = h === 4; if (h === 4) $('sfRCable').value = 0;
  const como = { 2: 'A 2 hilos se mide el elemento más los <b>dos</b> conductores: escriba la resistencia <b>total</b> de ambos (mídala con la punta en cortocircuito o desde la ficha del cable).',
    3: 'A 3 hilos queda un conductor sin compensar: mida con el multímetro entre los dos cables del mismo color y escriba la <b>mitad</b>.',
    4: 'A 4 hilos la resistencia de los cables no influye: no se corrige.' }[h];
  $('sfRCableNota').innerHTML = como + (h !== 4 && r > 0 ? ` &nbsp;·&nbsp; ${f(r, 3)} Ω equivalen a ≈ <b>${f(r / (r0 * 3.9083e-3), 2)} °C</b> de error si no se corrigen.` : '');
}
['sfNombre', 'sfSerie', 'sfTipo', 'sfHilos', 'sfClase', 'sfRCable', 'sfNotas'].forEach(id => $(id).addEventListener('input', () => { leerFormSens(); notaCable(); }));
['sfTipo', 'sfHilos', 'sfClase'].forEach(id => $(id).addEventListener('change', () => { leerFormSens(); notaCable(); }));
$('sfLista').onchange = formSens;
const nuevoId = () => Math.random().toString(36).slice(2, 10) + Date.now().toString(36).slice(-4);
$('btnSensNuevo').onclick = () => {
  const p = { id: nuevoId(), nombre: 'Sensor nuevo', serie: '', r0: 100, hilos: 3, rCableOhm: 0, claseObjetivo: 'B', notas: '' };
  sensEdit.perfiles.push(p); llenarListaSens(p.id); $('sfNombre').select();
};
$('btnSensDuplicar').onclick = () => {
  const o = perfilSel(); if (!o) return;
  const p = { ...o, id: nuevoId(), nombre: (o.nombre + ' (copia)').slice(0, 60) };
  sensEdit.perfiles.push(p); llenarListaSens(p.id); $('sfNombre').select();
};
$('btnSensBorrar').onclick = ev => {
  const p = perfilSel(); if (!p || sensEdit.perfiles.length < 2) return;
  confirmarEnBoton(ev.currentTarget, { etiqueta: '¿Eliminar? Clic de nuevo', detalle: `Se quitará "${p.nombre}" al guardar. Las pruebas ya hechas no se modifican.` }, () => {
    sensEdit.perfiles = sensEdit.perfiles.filter(x => x.id !== p.id); llenarListaSens();
  });
};
$('btnSensGuardar').onclick = async () => {
  leerFormSens();
  const p = perfilSel(); if (!p) return;
  const err = !p.nombre ? 'Escriba un nombre para el sensor.' : !(p.rCableOhm >= 0 && p.rCableOhm <= 20) ? 'La R de cable debe estar entre 0 y 20 Ω.' : '';
  $('sfMsg').textContent = err; $('sfMsg').hidden = !err; if (err) return;
  if (await guardarCatalogo({ ...sensEdit, activo: p.id }, `Sensor en prueba: ${p.nombre}`)) $('dlgSensores').close();
};
$('btnSensores').onclick = abrirSensores;
$('btnSensCerrar').onclick = () => $('dlgSensores').close();
$('btnBarrido').onclick = ev => {
  const c = configBarrido(), p = puntosPrevios(c);
  if (!p.length) return aviso('warn', 'La prueba no tiene puntos válidos.');
  const txt = c.modo === 'rampa'
    ? `Se encenderá el calentamiento, el pozo irá a ${c.inicio} °C y luego hará una rampa continua hasta ${c.fin} °C${c.idaYVuelta ? ' y de vuelta' : ''} a ${c.velocidadCPorMin} °C/min.`
    : `Se encenderá el calentamiento y el pozo recorrerá ${p.length} puntos: ${p.join(' → ')} °C`;
  confirmarEnBoton(ev.currentTarget, { etiqueta: '¿Iniciar? Clic de nuevo', detalle: txt }, () => accion(() => api('/api/barrido/iniciar', c)));
};
$('btnDetener').onclick = ev => confirmarEnBoton(ev.currentTarget, { etiqueta: '¿Detener? Clic de nuevo', detalle: 'La consigna queda en el último valor.' },
  () => accion(() => api('/api/barrido/detener', {})));
$('btnSonido').onclick = pitido;
$('btnCopiarImg').onclick =() => copiarImagen(imagenGraficas());
$('btnPng').onclick = () => descargarImagen(imagenGraficas());
$('btnInfCerrar').onclick = () => $('dlgFin').close();
$('dlgFin').addEventListener('close', detenerAlarma);
$('btnSilenciar').onclick = detenerAlarma;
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
async function abrirHistorial() {
  const lista = await api('/api/sesiones').catch(() => []);
  $('hSesion').innerHTML = lista.map(s => `<option value="${s.nombre}">${s.nombre.replace('.csv', '')} · ${new Date(s.modificado).toLocaleString()} · ${(s.bytes / 1024).toFixed(0)} kB${s.actual ? ' · ACTUAL' : ''}${s.simulado ? ' · simulado' : ''}</option>`).join('')
    || '<option value="">(no hay sesiones guardadas)</option>';
  $('dlgHist').showModal(); graficasHistorial();
  if (lista.length) cargarHistorial();
}
async function cargarHistorial() {
  const nom = $('hSesion').value; if (!nom) return;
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
$('btnHistCargar').onclick = cargarHistorial;
$('hSesion').onchange = cargarHistorial;
$('btnHistCerrar').onclick = () => $('dlgHist').close();
$('btnInfImg').onclick = async () => { const i = new Image(); i.src = $('infImg').src; await i.decode(); const c = document.createElement('canvas'); c.width = i.naturalWidth; c.height = i.naturalHeight; c.getContext('2d').drawImage(i, 0, 0); copiarImagen(c); };
$('btnInfPdf').onclick = () => { document.body.classList.add('imprimiendo'); window.print(); };
window.addEventListener('afterprint', () => document.body.classList.remove('imprimiendo'));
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
  $('sFallaAbierto').checked = c.fallaSensorAbierto; $('sFallaCom').checked = c.fallaComunicacion;
  $('sPreset').value = ['real', 'ideal', 'claseA', 'claseB', 'fuera'].includes(c.preset) ? c.preset : 'personalizado';
  notaSim(); estadoSim();
}
function leerSim() {
  const c = { ...simCfg };
  for (const [id, k] of Object.entries(SIM)) c[k] = +$(id).value;
  c.fallaSensorAbierto = $('sFallaAbierto').checked; c.fallaComunicacion = $('sFallaCom').checked;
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
cargarSensores();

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
  btnSonido: ['Probar aviso', 'Hace sonar el aviso de fin de prueba (tres pitidos). Úselo una vez para que el navegador permita el sonido.']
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
  'Clasificación': 'Mejor clase IEC 60751 (AA, A, B, C) cuya tolerancia contiene el error medido.',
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
})();
