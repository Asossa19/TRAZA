/* Gestor CT · informe de una prueba (un solo formato para la Estación y para el servidor).
   Entrada: el "paquete" de la prueba tal como lo envía la Estación (snake_case: puntos, muestras, equipo, sensor, config…)
   más datos de contexto (tag, central, técnico, estado, revisión). Salida: HTML con gráficas SVG, idéntico en ambos lados.
   Uso:  GestorCTInforme.html(paquete, extra)  ·  GestorCTInforme.imprimir(paquete, extra)                      */
(function () {
  'use strict';
  const esc = v => String(v ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const num = v => (v === null || v === undefined || v === '' || !isFinite(+v)) ? null : +v;
  const f = (v, d = 3) => num(v) === null ? '—' : (+v).toFixed(d);
  const fs = (v, d = 3) => num(v) === null ? '—' : ((+v > 0 ? '+' : '') + (+v).toFixed(d));
  const fecha = iso => iso ? new Date(iso).toLocaleString('es-CR', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: false }) : '—';
  const hms = s => { s = Math.max(0, Math.round(s)); const h = Math.floor(s / 3600), m = Math.floor(s % 3600 / 60), x = s % 60; return (h ? h + ':' + String(m).padStart(2, '0') : m) + ':' + String(x).padStart(2, '0'); };
  const TIPO = { multipunto: 'Multipunto', punto_unico: 'Punto único', histeresis: 'Histéresis' };
  const MOMENTO = { as_found: 'As-found', as_left: 'As-left' };
  const TOL = { AA: [0.10, 0.0017], A: [0.15, 0.002], B: [0.30, 0.005], C: [0.60, 0.01] };
  const tol = (clase, t) => TOL[clase] ? TOL[clase][0] + TOL[clase][1] * Math.abs(t) : null;
  const ORDEN = ['AA', 'A', 'B', 'C'];
  const claseDe = (e, t) => ORDEN.find(c => Math.abs(e) <= tol(c, t)) || 'Fuera de clase';
  const ticks = (a, b, n) => {
    if (!(b > a)) return [a];
    const p = Math.pow(10, Math.floor(Math.log10((b - a) / n))); const s = [1, 2, 2.5, 5, 10].map(k => k * p).find(k => (b - a) / k <= n) || 10 * p;
    const r = []; for (let v = Math.ceil(a / s - 1e-9) * s; v <= b + 1e-9; v += s) r.push(+v.toFixed(6)); return r;
  };

  /* ---------- Gráfica 1: temperaturas en el tiempo, ajustada a la duración de la prueba ---------- */
  function graficaTiempo(pq) {
    const ms = (pq.muestras || []).filter(m => m.hora);
    if (ms.length < 2) return '<div class="ict-vacio">Sin muestras para graficar.</div>';
    const t0 = new Date(ms[0].hora).getTime();
    const x = m => (new Date(m.hora).getTime() - t0) / 1000;
    const paso = Math.max(1, Math.ceil(ms.length / 1200));   // a lo sumo ~1200 puntos por línea
    const sel = ms.filter((_, i) => i % paso === 0 || i === ms.length - 1);
    const series = [['bloque', 'Bloque', 'ict-l-bloque'], ['consigna', 'Consigna', 'ict-l-sp'], ['t_ref', 'Referencia (CH1)', 'ict-l-ref'], ['t_sen', 'Sensor (CH2)', 'ict-l-sen']];
    const vals = sel.flatMap(m => series.map(([k]) => num(m[k]))).filter(v => v !== null);
    if (!vals.length) return '<div class="ict-vacio">Sin datos de temperatura.</div>';
    let y0 = Math.min(...vals), y1 = Math.max(...vals); const my = Math.max(0.5, (y1 - y0) * 0.06); y0 -= my; y1 += my;
    const xMax = Math.max(1, x(ms[ms.length - 1]));
    const W = 900, H = 260, m = { l: 46, r: 12, t: 16, b: 30 };
    const X = s => m.l + s / xMax * (W - m.l - m.r), Y = v => m.t + (y1 - v) / (y1 - y0) * (H - m.t - m.b);
    // Ventanas de registro de cada punto (de "estable" a "fin")
    const ventanas = (pq.puntos || []).map(p => {
      if (!p.estable || !p.fin) return '';
      const a = (new Date(p.estable).getTime() - t0) / 1000, b = (new Date(p.fin).getTime() - t0) / 1000;
      if (!(b > a)) return '';
      return `<rect class="ict-ventana" x="${X(Math.max(0, a))}" y="${m.t}" width="${Math.max(1, X(Math.min(xMax, b)) - X(Math.max(0, a)))}" height="${H - m.t - m.b}"/>
        <text class="ict-ventana-txt" x="${(X(Math.max(0, a)) + X(Math.min(xMax, b))) / 2}" y="${m.t + 11}" text-anchor="middle">P${p.n}</text>`;
    }).join('');
    const linea = (k, cls) => { const pts = sel.filter(s => num(s[k]) !== null).map(s => `${X(x(s)).toFixed(1)},${Y(+s[k]).toFixed(1)}`); return pts.length > 1 ? `<polyline class="${cls}" points="${pts.join(' ')}"/>` : ''; };
    const xt = ticks(0, xMax, 8), yt = ticks(y0, y1, 6);
    return `<svg class="ict-svg" viewBox="0 0 ${W} ${H}" role="img" aria-label="Temperaturas durante la prueba">
      ${ventanas}
      <g class="ict-ejes">${yt.map(v => `<line x1="${m.l}" x2="${W - m.r}" y1="${Y(v)}" y2="${Y(v)}"/><text x="${m.l - 6}" y="${Y(v) + 4}" text-anchor="end">${v}</text>`).join('')}
      ${xt.map(v => `<text x="${X(v)}" y="${H - m.b + 16}" text-anchor="middle">${hms(v)}</text>`).join('')}</g>
      <text class="ict-eje-tit" transform="translate(11 ${(H - m.b) / 2}) rotate(-90)" text-anchor="middle">°C</text>
      ${series.map(([k, , c]) => linea(k, c)).join('')}
    </svg>
    <div class="ict-leyenda">${series.map(([, t, c]) => `<span><i class="${c}"></i>${t}</span>`).join('')}<span><i class="ict-l-ventana"></i>Registro de cada punto</span><span class="ict-tenue">Eje horizontal: tiempo desde el inicio (min:s)</span></div>`;
  }

  // Clase con la que se evalúa: «NA» (no aplica) se evalúa como clase C (decisión del usuario, 28-11-2026).
  const claseEval = c => c === 'NA' ? 'C' : c;

  /* ---------- Gráfica 2: error del sensor (CH2 − CH1) en el tiempo, como en el graficador de la Estación ----------
     Cada muestra de la prueba, con la tolerancia de la clase del sensor (según la temperatura de referencia de ese momento),
     las ventanas de registro de cada punto y, en cada una, el error medio que va a la tabla y a la gráfica por punto.
     Muestra por qué solo cuenta la ventana de registro: en cada subida el sensor se atrasa respecto de la referencia. */
  function graficaErrorTiempo(pq) {
    const ms = (pq.muestras || []).filter(m => m.hora && num(m.t_ref) !== null && num(m.t_sen) !== null);
    if (ms.length < 2) return '<div class="ict-vacio">Sin muestras del sensor y la referencia para graficar el error.</div>';
    const clase = claseEval(pq.clase_objetivo);
    const t0 = new Date((pq.muestras.find(m => m.hora) || ms[0]).hora).getTime();
    const x = m => (new Date(m.hora).getTime() - t0) / 1000;
    const paso = Math.max(1, Math.ceil(ms.length / 1200));
    const sel = ms.filter((_, i) => i % paso === 0 || i === ms.length - 1);
    const err = m => +m.t_sen - +m.t_ref;
    const tl = m => tol(clase, +m.t_ref);
    const vals = sel.map(err).concat(TOL[clase] ? sel.flatMap(m => [tl(m), -tl(m)]) : []);
    // Arriba se deja lugar para el valor del error medio; abajo, para el rótulo P1, P2… de cada ventana.
    let y0 = Math.min(...vals, 0), y1 = Math.max(...vals, 0); const my = Math.max(0.2, (y1 - y0) * 0.08); y0 -= my * 2; y1 += my * 2.5;
    const xMax = Math.max(1, x(ms[ms.length - 1]));
    const W = 900, H = 220, m = { l: 46, r: 12, t: 16, b: 30 };
    const X = s => m.l + Math.max(0, Math.min(xMax, s)) / xMax * (W - m.l - m.r), Y = v => m.t + (y1 - v) / (y1 - y0) * (H - m.t - m.b);
    // Ventanas de registro (debajo de la curva) y, encima, el error medio de cada una (el de la tabla).
    const vs = (pq.puntos || []).filter(p => p.estable && p.fin).map(p => ({ p, a: (new Date(p.estable).getTime() - t0) / 1000, b: (new Date(p.fin).getTime() - t0) / 1000 })).filter(v => v.b > v.a);
    const ventanas = vs.map(({ p, a, b }) => `<rect class="ict-ventana" x="${X(a)}" y="${m.t}" width="${Math.max(1, X(b) - X(a))}" height="${H - m.t - m.b}"/>
        <text class="ict-ventana-txt" x="${(X(a) + X(b)) / 2}" y="${H - m.b - 5}" text-anchor="middle">P${p.n}</text>`).join('');
    const medias = vs.filter(({ p }) => num(p.error) !== null).map(({ p, a, b }) => { const no = p.cumple === false || p.cumple === 0, xm = (X(a) + X(b)) / 2;
      return `<circle class="ict-pt ${no ? 'no' : ''}" cx="${xm}" cy="${Y(+p.error)}" r="4"><title>P${p.n} · error medio ${fs(p.error)} °C en el registro</title></circle>
        <text class="ict-pt-txt" x="${xm}" y="${Y(+p.error) - 8}" text-anchor="middle">${fs(p.error)}</text>`; }).join('');
    const linea = (fn, cls) => `<polyline class="${cls}" points="${sel.map(s => `${X(x(s)).toFixed(1)},${Y(fn(s)).toFixed(1)}`).join(' ')}"/>`;
    const banda = TOL[clase] ? `<polygon class="ict-tol" points="${sel.map(s => `${X(x(s)).toFixed(1)},${Y(tl(s)).toFixed(1)}`).join(' ')} ${[...sel].reverse().map(s => `${X(x(s)).toFixed(1)},${Y(-tl(s)).toFixed(1)}`).join(' ')}"/>
      ${linea(tl, 'ict-tol-borde')}${linea(s => -tl(s), 'ict-tol-borde')}` : '';
    const xt = ticks(0, xMax, 8), yt = ticks(y0, y1, 6);
    return `<svg class="ict-svg" viewBox="0 0 ${W} ${H}" role="img" aria-label="Error del sensor durante la prueba">
      ${banda}${ventanas}
      <g class="ict-ejes">${yt.map(v => `<line x1="${m.l}" x2="${W - m.r}" y1="${Y(v)}" y2="${Y(v)}"/><text x="${m.l - 6}" y="${Y(v) + 4}" text-anchor="end">${v}</text>`).join('')}
      ${xt.map(v => `<text x="${X(v)}" y="${H - m.b + 16}" text-anchor="middle">${hms(v)}</text>`).join('')}</g>
      <line class="ict-cero" x1="${m.l}" x2="${W - m.r}" y1="${Y(0)}" y2="${Y(0)}"/>
      <text class="ict-eje-tit" transform="translate(11 ${(H - m.b) / 2}) rotate(-90)" text-anchor="middle">Error (°C)</text>
      ${linea(err, 'ict-l-sen')}
      ${medias}
    </svg>
    <div class="ict-leyenda"><span><i class="ict-l-sen"></i>Error del sensor (CH2 − CH1), cada muestra</span>${TOL[clase] ? `<span><i class="ict-l-tolb"></i>Tolerancia clase ${esc(clase)} (IEC 60751)</span>` : ''}<span><i class="ict-l-ventana"></i>Registro de cada punto</span><span><i class="ict-l-pt"></i>Error medio del registro (el de la tabla; en rojo si está fuera de tolerancia)</span><span class="ict-tenue">Eje horizontal: tiempo desde el inicio (min:s)</span></div>`;
  }

  /* ---------- Gráfica 3: error del sensor contra la temperatura, con la tolerancia de la clase ---------- */
  function graficaError(pq) {
    const clase = claseEval(pq.clase_objetivo);
    const ps = (pq.puntos || []).filter(p => num(p.t_ref) !== null && num(p.error) !== null);
    if (!ps.length) return '<div class="ict-vacio">Sin puntos con error del sensor.</div>';
    let x0 = Math.min(...ps.map(p => +p.t_ref)), x1 = Math.max(...ps.map(p => +p.t_ref));
    if (x1 - x0 < 10) { const c = (x0 + x1) / 2; x0 = c - 5; x1 = c + 5; }
    const dx = (x1 - x0) * 0.08; x0 -= dx; x1 += dx;
    // Escala vertical: la que deja ver bien los puntos; la tolerancia se muestra entera salvo que sea mucho mayor (se recorta).
    const datos = Math.max(...ps.map(p => Math.abs(+p.error) + (num(p.u_exp) || 0)), 0.02);
    const tmax = Math.max(tol(clase, x0) || 0, tol(clase, x1) || 0);
    const y1 = Math.max(datos * 1.35, Math.min(tmax * 1.12, datos * 4)), y0 = -y1;
    const W = 900, H = 240, m = { l: 52, r: 12, t: 12, b: 32 };
    const X = t => m.l + (t - x0) / (x1 - x0) * (W - m.l - m.r), Y = e => m.t + (y1 - Math.max(y0, Math.min(y1, e))) / (y1 - y0) * (H - m.t - m.b);
    const banda = TOL[clase] ? `<path class="ict-tol" d="M${X(x0)},${Y(tol(clase, x0))} L${X(x1)},${Y(tol(clase, x1))} L${X(x1)},${Y(-tol(clase, x1))} L${X(x0)},${Y(-tol(clase, x0))} Z"/>
      <path class="ict-tol-borde" d="M${X(x0)},${Y(tol(clase, x0))} L${X(x1)},${Y(tol(clase, x1))} M${X(x0)},${Y(-tol(clase, x0))} L${X(x1)},${Y(-tol(clase, x1))}"/>` : '';
    const recorte = tmax > y1 ? `<text class="ict-nota-graf" x="${W - m.r - 4}" y="${m.t + 12}" text-anchor="end">Tolerancia clase ${esc(clase)}: ±${f(tol(clase, x0), 2)} a ±${f(tol(clase, x1), 2)} °C (fuera de escala)</text>` : '';
    const orden = [...ps].sort((a, b) => a.n - b.n);
    return `<svg class="ict-svg" viewBox="0 0 ${W} ${H}" role="img" aria-label="Error del sensor contra la temperatura de referencia">
      ${banda}
      <g class="ict-ejes">${ticks(y0, y1, 6).map(t => `<line x1="${m.l}" x2="${W - m.r}" y1="${Y(t)}" y2="${Y(t)}"/><text x="${m.l - 6}" y="${Y(t) + 4}" text-anchor="end">${t}</text>`).join('')}
      ${ticks(x0, x1, 9).map(t => `<text x="${X(t)}" y="${H - m.b + 16}" text-anchor="middle">${t}</text>`).join('')}</g>
      <line class="ict-cero" x1="${m.l}" x2="${W - m.r}" y1="${Y(0)}" y2="${Y(0)}"/>
      <text class="ict-eje-tit" x="${(W + m.l) / 2}" y="${H - 2}" text-anchor="middle">Temperatura de referencia (°C)</text>
      <text class="ict-eje-tit" transform="translate(12 ${(H - m.b) / 2}) rotate(-90)" text-anchor="middle">Error (°C)</text>
      <polyline class="ict-l-error" points="${orden.map(p => `${X(+p.t_ref)},${Y(+p.error)}`).join(' ')}"/>
      ${ps.map(p => { const no = p.cumple === false || p.cumple === 0; const u = num(p.u_exp);
        return `${u ? `<line class="ict-u" x1="${X(+p.t_ref)}" x2="${X(+p.t_ref)}" y1="${Y(+p.error - u)}" y2="${Y(+p.error + u)}"/>` : ''}
        <circle class="ict-pt ${no ? 'no' : ''} ${p.sentido === 'baja' ? 'baja' : ''}" cx="${X(+p.t_ref)}" cy="${Y(+p.error)}" r="5"><title>P${p.n} · ${f(p.t_ref, 2)} °C · error ${fs(p.error)} ± ${f(u)} °C</title></circle>
        <text class="ict-pt-txt" x="${X(+p.t_ref)}" y="${Y(+p.error) - 9}" text-anchor="middle">${fs(p.error)}</text>`; }).join('')}
      ${recorte}
    </svg>
    <div class="ict-leyenda"><span><i class="ict-l-tolb"></i>Tolerancia clase ${esc(clase || '—')} (IEC 60751)</span><span><i class="ict-l-err"></i>Error del sensor ± U (k=2)</span><span><i class="ict-l-no"></i>Fuera de tolerancia</span>${ps.some(p => p.sentido === 'baja') ? '<span><i class="ict-l-baja"></i>Bajada (histéresis)</span>' : ''}</div>`;
  }

  /* ---------- Resumen ---------- */
  function resumen(pq) {
    const ps = (pq.puntos || []).filter(p => num(p.error) !== null);
    if (!ps.length) return null;
    const es = ps.map(p => +p.error), abs = es.map(Math.abs);
    const porSp = {}; ps.forEach(p => (porSp[p.consigna] = porSp[p.consigna] || []).push(+p.error));
    const hist = Object.values(porSp).filter(v => v.length > 1).map(v => Math.max(...v) - Math.min(...v));
    const clases = ps.map(p => claseDe(+p.error, num(p.t_ref) ?? +p.consigna));
    const peor = clases.sort((a, b) => (ORDEN.indexOf(b) + 5 * (b === 'Fuera de clase')) - (ORDEN.indexOf(a) + 5 * (a === 'Fuera de clase')))[0];
    return { n: ps.length, media: es.reduce((a, b) => a + b, 0) / es.length, max: Math.max(...abs), umax: Math.max(...ps.map(p => num(p.u_exp) || 0)),
      hist: hist.length ? Math.max(...hist) : null, peor };
  }

  /* ---------- Ficha del sensor (llenada antes de la prueba): revisión visual, observaciones, confirmaciones y fotos ----------
     Fotos: en la Estación vienen dentro del JSON (datos base64); en el servidor se piden por URL (ex.urlFoto(n)). */
  const REV_ITEMS = { vaina: 'Vaina / funda', cabezal: 'Cabezal y borneras', cable: 'Cable y conexión' };
  const REV_VAL = { bien: ['Bien', 'ok'], danado: ['Con daño', 'err'], na: ['No aplica', ''] };
  function fichaHtml(pq, ex) {
    const fi = pq.ficha; if (!fi) return '';
    const src = x => x.datos ? `data:${esc(x.mime)};base64,${x.datos}` : ex.urlFoto ? ex.urlFoto(x.n) : '';
    const fotos = (fi.fotos || []).map(x => ({ x, u: src(x) })).filter(o => o.u);
    return `<section class="ict-ficha"><h3>Ficha del sensor (antes de la prueba)</h3>
      <div class="ict-ficha-grid">
        <div><table class="ict-tabla ict-rev"><tbody>${Object.entries(fi.revision || {}).map(([k, v]) => { const [t, c] = REV_VAL[v] || [v, '']; return `<tr><td>${esc(REV_ITEMS[k] || k)}</td><td><span class="ict-chip ${c}">${t}</span></td></tr>`; }).join('')}</tbody></table>
          <div class="ict-obs">${esc(fi.observaciones || '')}</div>
          <div class="ict-tenue ict-conf">${fi.serie_confirmada ? '✔ Serie verificada en el sensor físico' : ''}${fi.dimensiones_confirmadas ? ' · ✔ Dimensiones confirmadas' : ''}${fi.sensor_cambiado === true ? ' · <b>Sensor cambiado en esta visita</b>' : fi.sensor_cambiado === false ? ' · Mismo sensor que tenía el tag' : ''}${fi.preparada ? ` · ficha del ${fecha(fi.preparada)}` : ''}</div></div>
        ${fotos.length ? `<div class="ict-fotos">${fotos.map(o => `<img src="${o.u}" alt="Foto ${o.x.n} del sensor">`).join('')}</div>` : ''}
      </div></section>`;
  }

  const ESTADO = { sin_enviar: ['Sin enviar', 'warn'], pendiente: ['Pendiente de envío', 'warn'], enviando: ['Enviando…', ''], recibida: ['Por aprobar', 'warn'],
    aprobada: ['Aprobada', 'ok'], rechazada: ['Rechazada', 'err'], simulada: ['Simulada', 'sim'], descartada: ['Descartada', 'err'] };

  /* ---------- Informe completo ---------- */
  function html(pq, ex = {}) {
    estilos();
    const s = pq.sensor || {}, eq = pq.equipo || {}, r = resumen(pq);
    const veredicto = { cumple: ['CUMPLE', 'ok'], no_cumple: ['NO CUMPLE', 'err'], sin_veredicto: ['SIN VEREDICTO', ''] }[pq.resultado] || [pq.resultado || '—', ''];
    const dur = pq.inicio && pq.fin ? (new Date(pq.fin) - new Date(pq.inicio)) / 1000 : null;
    const kv = filas => filas.filter(([, v]) => v !== null && v !== undefined && v !== '').map(([k, v]) => `<dt>${k}</dt><dd>${v}</dd>`).join('');
    const revision = ex.estado === 'aprobada' || ex.estado === 'rechazada'
      ? `<b>${ex.estado === 'aprobada' ? 'Aprobada' : 'Rechazada'}</b> por ${esc(ex.revisor || '—')} el ${fecha(ex.revisada)}.${ex.observaciones_ingeniero ? `<div class="ict-obs">${esc(ex.observaciones_ingeniero)}</div>` : ''}`
      : pq.simulada ? 'Prueba simulada: sin revisión del ingeniero.' : ex.estado === 'descartada' ? 'Descartada por el técnico: no se envió al servidor.' : 'Pendiente de revisión por el ingeniero.';
    // Prueba corregida después de enviada (tag, clase u observaciones): revisión N, con su motivo. Lo medido no cambia.
    const k = ex.rev > 0 ? ex.correccion : null;
    const notaRev = ex.rev > 0 ? `<div class="ict-obs"><b>Revisión ${ex.rev}</b> (sustituye a la revisión ${ex.rev - 1})${k ? `: corregida el ${fecha(k.revisada || k.solicitada)}${k.revisor_nombre || k.revisor ? ', aprobada por ' + esc(k.revisor_nombre || k.revisor) : ''}. Motivo: ${esc(k.motivo)}` : ''}. Las mediciones son las originales.</div>` : '';
    return `<article class="ict">
      <header class="ict-cab">
        <img class="ict-logo" src="comun/logo-coopelesca-electricidad.png" alt="Coopelesca Electricidad">
        <div class="ict-cab-der"><div class="ict-titulo">Informe de calibración por comparación</div>
          <div class="ict-sub">${esc(TIPO[pq.tipo] || pq.tipo)}${pq.momento ? ' · ' + esc(MOMENTO[pq.momento] || pq.momento) : ''} · ${fecha(pq.inicio)}${ex.rev > 0 ? ' · Rev. ' + ex.rev : ''}</div>
          <div class="ict-emisor">Generación · Unidad de Automatización · Gestor de Calibraciones de Temperatura</div></div>
      </header>
      <div class="ict-franja"><i></i><i></i></div>
      ${pq.simulada ? '<div class="ict-aviso sim">PRUEBA SIMULADA (simulador del pozo): sin validez metrológica.</div>' : ''}
      <section class="ict-veredicto ${veredicto[1]}">
        <div class="ict-ver-txt">${veredicto[0]}</div>
        <div class="ict-ver-det">Clase objetivo <b>${esc(pq.clase_objetivo || '—')}</b> (IEC 60751)${r ? ` · peor punto: clase ${esc(r.peor)}` : ''} · ${(pq.puntos || []).length} punto${(pq.puntos || []).length === 1 ? '' : 's'}</div>
      </section>
      <section class="ict-datos">
        <dl>${kv([['Tag', ex.tag ? `<b class="ict-mono">${esc(ex.tag)}</b>${ex.tid ? ` <span class="ict-tenue">(${esc(ex.tid)})</span>` : ''}` : '<i>Prueba libre (sin tag)</i>'],
          ['Central', esc(ex.central || '')], ['Descripción', esc(ex.descripcion || '')], ['Técnico', esc(ex.tecnico || '')],
          ['Ronda', pq.fuera_ronda ? `<b>Fuera de ronda</b>${pq.motivo_fuera_ronda ? ' · ' + esc(pq.motivo_fuera_ronda) : ''}` : esc(ex.ronda || '')],
          ['Inicio · fin', `${fecha(pq.inicio)} → ${fecha(pq.fin)}${dur ? ` (${hms(dur)})` : ''}`], ['Terminación', esc(pq.terminacion || '')]])}</dl>
        <dl>${kv([['Sensor', esc([s.fabricante, s.modelo].filter(Boolean).join(' ') || 'Sin marca ni modelo')], ['Serie', s.serie ? `<span class="ict-mono">${esc(s.serie)}</span>` : '<span class="ict-tenue">sin serie</span>'],
          ['Elemento', `${esc(s.elemento || s.tipo || '')}${s.hilos ? ` · ${s.hilos} hilos` : ''}${num(s.r_cable_ohm) ? ` · R cable ${f(s.r_cable_ohm, 3)} Ω` : ''}`],
          ['Patrón', `${esc([eq.fabricante, eq.modelo].filter(Boolean).join(' '))} serie ${esc(eq.serie || '—')}`], ['Referencia CH1', esc(eq.sonda_ref || '')],
          ['U referencia', num(eq.incert_ref_k2_c) !== null ? `±${f(eq.incert_ref_k2_c, 3)} °C (k=2)` : ''], ['Estación', `${esc(pq.estacion || '')}${pq.version_estacion ? ' · v' + esc(pq.version_estacion) : ''}`]])}</dl>
      </section>
      ${fichaHtml(pq, ex)}
      ${r ? `<section class="ict-kpis">
        <div><span>Error medio</span><b>${fs(r.media)} °C</b></div><div><span>Error máximo</span><b>±${f(r.max)} °C</b></div>
        <div><span>U expandida máx.</span><b>±${f(r.umax)} °C</b></div><div><span>Histéresis</span><b>${r.hist === null ? '—' : f(r.hist) + ' °C'}</b></div>
        <div><span>Peor clase alcanzada</span><b>${esc(r.peor)}</b></div></section>` : ''}
      <section class="ict-graf"><h3>Temperaturas durante la prueba</h3>${graficaTiempo(pq)}</section>
      <section class="ict-graf"><h3>Error del sensor durante la prueba (CH2 − CH1)</h3>${graficaErrorTiempo(pq)}</section>
      <section class="ict-graf"><h3>Error del sensor en cada punto</h3>${graficaError(pq)}</section>
      <section><h3>Resultados por punto</h3><table class="ict-tabla"><thead><tr><th>#</th><th>Sentido</th><th>Consigna</th><th>T ref (°C)</th><th>T sensor (°C)</th><th>R (Ω)</th>
        <th>Error (°C)</th><th>U k=2 (°C)</th><th>Tolerancia (°C)</th><th>Resultado</th></tr></thead><tbody>
        ${(pq.puntos || []).map(p => { const c = p.cumple === true || p.cumple === 1 ? ['Cumple', 'ok'] : p.cumple === false || p.cumple === 0 ? ['No cumple', 'err'] : ['—', ''];
          return `<tr><td>${p.n}</td><td>${p.sentido === 'baja' ? '↓ baja' : '↑ sube'}</td><td>${f(p.consigna, 1)}</td><td>${f(p.t_ref)}</td><td>${f(p.t_sen)}</td><td>${f(p.r_sen, 3)}</td>
            <td><b>${fs(p.error)}</b></td><td>±${f(p.u_exp)}</td><td>±${f(p.tolerancia)}</td><td><span class="ict-chip ${c[1]}">${c[0]}</span></td></tr>`; }).join('')}
      </tbody></table></section>
      <section class="ict-obs-sec"><h3>Observaciones del técnico</h3><div class="ict-obs">${pq.notas ? esc(pq.notas) : '<span class="ict-tenue">Sin observaciones.</span>'}</div></section>
      <section class="ict-obs-sec"><h3>Revisión del ingeniero</h3><div class="ict-obs">${revision}</div>${notaRev}</section>
      <section class="ict-firmas">
        <div class="ict-firma">
          <div class="ict-firma-espacio"></div>
          <div class="ict-firma-linea"></div>
          <b>Firma del técnico que realizó la prueba</b>
          <div>${ex.tecnico ? esc(ex.tecnico) : 'Nombre: ______________________________'}</div>
          <div class="ict-tenue">${pq.fin || pq.inicio ? `Prueba realizada el ${fecha(pq.fin || pq.inicio)}` : 'Fecha: ____________'}</div>
        </div>
      </section>
      <footer class="ict-pie"><div class="ict-pie-marca">COOPELESCA R.L. · Generación</div>Error = media de (sensor − referencia) en la ventana de registro de cada punto. Tolerancias IEC 60751; incertidumbre expandida con k = 2 (GUM, JCGM 100).
        ${ex.hash ? `<br>Huella SHA-256 de los datos: <span class="ict-mono">${esc(ex.hash)}</span>` : ''}<br>Id de la prueba: <span class="ict-mono">${esc(pq.id || '')}</span></footer>
    </article>`;
  }

  /* ---------- Vista compacta: gráficas y cifras de una prueba (ficha del tag, "Última prueba") ---------- */
  function compacto(pq, ex = {}) {
    estilos();
    const r = resumen(pq);
    const ver = { cumple: ['Cumple', 'ok'], no_cumple: ['No cumple', 'err'], sin_veredicto: ['Sin veredicto', ''] }[pq.resultado] || [pq.resultado || '—', ''];
    const est = ESTADO[ex.estado];
    // Solo las cifras principales del informe: resultado, revisión, tipo, error máximo y peor clase.
    return `<div class="ict ict-mini">
      <section class="ict-kpis ict-mini-kpis">
        <div class="ict-kpi-${ver[1]}"><span>Resultado</span><b>${ver[0]}</b></div>
        <div><span>Revisión</span><b>${est ? est[0] : '—'}</b></div>
        <div><span>Tipo</span><b>${esc(TIPO[pq.tipo] || pq.tipo)}${pq.momento ? ' · ' + esc(MOMENTO[pq.momento] || pq.momento) : ''}</b></div>
        <div><span>Error máximo</span><b>${r ? '±' + f(r.max) + ' °C' : '—'}</b></div>
        <div><span>Peor clase (objetivo ${esc(pq.clase_objetivo || '—')})</span><b>${r ? esc(r.peor) : '—'}</b></div>
      </section>
      <div class="ict-mini-pie ict-tenue">${fecha(pq.inicio)}${ex.tecnico ? ' · ' + esc(ex.tecnico) : ''}${pq.fuera_ronda ? ' · <b>Fuera de ronda</b>' : ''}</div>
      <div class="ict-mini-graf">
        <section class="ict-graf"><h3>Temperaturas durante la prueba</h3>${graficaTiempo(pq)}</section>
        <section class="ict-graf"><h3>Error del sensor durante la prueba (CH2 − CH1)</h3>${graficaErrorTiempo(pq)}</section>
        <section class="ict-graf"><h3>Error del sensor en cada punto</h3>${graficaError(pq)}</section>
      </div>
    </div>`;
  }

  /* ---------- Informe de CALIBRACIÓN DEL POZO (verificación y caracterización del bloque) ----------
     Entrada: el paquete de la calibración (equipo, config, constantes, lecturas, muestras) con patron, verificacion_patron y
     resultados (evaluación de la Estación). ex: técnico, estado, revisor, revisada, observaciones del ingeniero, hash. */
  const SI_NO = v => v === true ? '<span class="ict-chip ok">Cumple</span>' : v === false ? '<span class="ict-chip err">No cumple</span>' : '<span class="ict-tenue">—</span>';
  // Desviación (indicación − referencia) contra la temperatura, con U (k = 2) y el límite de Fluke ±0,2 °C.
  function graficaCalibracion(res) {
    const ps = (res?.puntos || []).filter(p => num(p.desviacion) !== null);
    if (!ps.length) return '<div class="ict-vacio">Sin puntos.</div>';
    let x0 = Math.min(...ps.map(p => p.consigna)), x1 = Math.max(...ps.map(p => p.consigna)); const dx = (x1 - x0) * 0.06 || 5; x0 -= dx; x1 += dx;
    const lim = ps[0].lim_exactitud || 0.2;
    const y1 = Math.max(lim * 1.25, ...ps.map(p => Math.abs(p.desviacion) + (p.U || 0)) .map(v => v * 1.15)), y0 = -y1;
    const W = 900, H = 240, m = { l: 52, r: 12, t: 12, b: 32 };
    const X = t => m.l + (t - x0) / (x1 - x0) * (W - m.l - m.r), Y = e => m.t + (y1 - e) / (y1 - y0) * (H - m.t - m.b);
    return `<svg class="ict-svg" viewBox="0 0 ${W} ${H}" role="img" aria-label="Desviación de la indicación del pozo contra la temperatura">
      <rect class="ict-tol" x="${X(x0)}" y="${Y(lim)}" width="${X(x1) - X(x0)}" height="${Y(-lim) - Y(lim)}"/>
      <path class="ict-tol-borde" d="M${X(x0)},${Y(lim)} L${X(x1)},${Y(lim)} M${X(x0)},${Y(-lim)} L${X(x1)},${Y(-lim)}"/>
      <g class="ict-ejes">${ticks(y0, y1, 6).map(t => `<line x1="${m.l}" x2="${W - m.r}" y1="${Y(t)}" y2="${Y(t)}"/><text x="${m.l - 6}" y="${Y(t) + 4}" text-anchor="end">${t}</text>`).join('')}
      ${ticks(x0, x1, 9).map(t => `<text x="${X(t)}" y="${H - m.b + 16}" text-anchor="middle">${t}</text>`).join('')}</g>
      <line class="ict-cero" x1="${m.l}" x2="${W - m.r}" y1="${Y(0)}" y2="${Y(0)}"/>
      <text class="ict-eje-tit" x="${(W + m.l) / 2}" y="${H - 2}" text-anchor="middle">Consigna (°C)</text>
      <text class="ict-eje-tit" transform="translate(12 ${(H - m.b) / 2}) rotate(-90)" text-anchor="middle">Indicación − ref. (°C)</text>
      <polyline class="ict-l-error" points="${ps.map(p => `${X(p.consigna)},${Y(p.desviacion)}`).join(' ')}"/>
      ${ps.map(p => `<line class="ict-u" x1="${X(p.consigna)}" x2="${X(p.consigna)}" y1="${Y(p.desviacion - p.U)}" y2="${Y(p.desviacion + p.U)}"/>
        ${['desviacion_sube', 'desviacion_baja'].filter(k => num(p[k]) !== null).map((k, i) => `<circle class="ict-pt ${k === 'desviacion_baja' ? 'baja' : ''}" cx="${X(p.consigna) + (i ? 6 : -6)}" cy="${Y(p[k])}" r="4"><title>${k === 'desviacion_baja' ? 'Bajando' : 'Subiendo'} · ${p.consigna} °C · ${fs(p[k])} °C</title></circle>`).join('')}
        <text class="ict-pt-txt" x="${X(p.consigna)}" y="${Y(p.desviacion + p.U) - 6}" text-anchor="middle">${fs(p.desviacion)}</text>`).join('')}
    </svg>
    <div class="ict-leyenda"><span><i class="ict-l-tolb"></i>Límite de exactitud de Fluke (±${lim} °C)</span><span><i class="ict-l-err"></i>Desviación media ± U (k=2)</span><span><i class="ict-l-err" style="width:9px;height:9px;border-radius:50%"></i>Subiendo</span><span><i class="ict-l-baja"></i>Bajando</span></div>`;
  }
  function htmlCalibracion(paq, ex = {}) {
    estilos();
    const res = paq.resultados || {}, cfg = paq.config || {}, k = paq.constantes || {}, pat = paq.patron, vp = paq.verificacion_patron || {}, eq = paq.equipo || {};
    const conf = { conforme: ['CONFORME', 'ok'], no_conforme: ['NO CONFORME', 'err'] }[res.conformidad] || ['SIN EVALUAR', ''];
    const borrador = !paq.simulada && !vp.listo;
    const kv = filas => filas.filter(([, v]) => v !== null && v !== undefined && v !== '').map(([a, b]) => `<dt>${a}</dt><dd>${b}</dd>`).join('');
    const lect = paq.lecturas || [];
    // Gráfica de tiempo: se reutiliza la del informe de pruebas con las ventanas de registro de cada paso.
    const tiempo = graficaTiempo({ muestras: paq.muestras || [], puntos: lect.map(l => ({ n: l.n, estable: new Date(new Date(l.fin).getTime() - (cfg.lecturas || 40) * (cfg.intervalo_s || 20) * 1000).toISOString(), fin: l.fin })) });
    const peor = (res.puntos || []).reduce((a, p) => !a || (p.U || 0) > (a.U || 0) ? p : a, null);
    const revisado = ex.estado === 'aprobada' || ex.estado === 'rechazada';
    const revision = revisado ? `<b>${ex.estado === 'aprobada' ? 'Aprobada' : 'Rechazada'}</b> por ${esc(ex.revisor || '—')} el ${fecha(ex.revisada)}.${ex.observaciones_ingeniero ? `<div class="ict-obs">${esc(ex.observaciones_ingeniero)}</div>` : ''}`
      : paq.simulada ? 'Calibración simulada (práctica): sin revisión del ingeniero.' : 'Pendiente de revisión por el ingeniero.';
    const coef = vp.coeficientes || {};
    return `<article class="ict">
      <header class="ict-cab">
        <img class="ict-logo" src="comun/logo-coopelesca-electricidad.png" alt="Coopelesca Electricidad">
        <div class="ict-cab-der"><div class="ict-titulo">Informe de calibración del pozo</div>
          <div class="ict-sub">Verificación y caracterización del bloque · ${fecha(paq.inicio)}</div>
          <div class="ict-emisor">Generación · Unidad de Automatización · Gestor de Calibraciones de Temperatura</div></div>
      </header>
      <div class="ict-franja"><i></i><i></i></div>
      ${paq.simulada ? '<div class="ict-aviso sim">CALIBRACIÓN SIMULADA (simulador del pozo): sin validez metrológica.</div>' : ''}
      ${borrador ? `<div class="ict-aviso sim">BORRADOR: ${!vp.registrado ? 'el patrón de referencia no está registrado' : vp.vigente !== true ? 'el certificado del patrón no estaba vigente' : 'los coeficientes de la sonda en el 9143 no coinciden con su certificado'}. No se puede enviar a aprobación.</div>` : ''}
      <section class="ict-veredicto ${conf[1]}">
        <div class="ict-ver-txt">${conf[0]}</div>
        <div class="ict-ver-det">Fluke 914X Technical Guide §7.5 y EURAMET cg-13 · ${(res.puntos || []).length} puntos${res.U_max != null ? ` · U máx. ±${f(res.U_max, 3)} °C (k = 2)` : ''}</div>
      </section>
      <section class="ict-datos">
        <dl>${kv([['Equipo', esc([eq.fabricante, eq.modelo].filter(Boolean).join(' '))], ['N.º de serie', `<span class="ict-mono">${esc(eq.serie || '')}</span>`], ['Firmware', esc(eq.firmware || '')],
          ['Técnico', esc(ex.tecnico || '')], ['Inicio · fin', `${fecha(paq.inicio)} → ${fecha(paq.fin)}`], ['Terminación', esc(paq.terminacion || '')],
          ['Inserto · agujero', esc([cfg.inserto, cfg.agujero].filter(Boolean).join(' · ') || '—')], ['Ambiente', cfg.ambiente_c != null ? `${f(cfg.ambiente_c, 1)} °C` : ''],
          ['Procedimiento', `remojo ${cfg.remojo_min} min · ${cfg.lecturas} lecturas cada ${cfg.intervalo_s} s${cfg.ida_y_vuelta ? ' · subiendo y bajando' : ''}`]])}</dl>
        <dl>${kv([['Patrón (sonda CH1)', pat ? `${esc([pat.fabricante, pat.modelo].filter(Boolean).join(' '))} · serie <span class="ict-mono">${esc(pat.serie)}</span>` : `<i>No registrado</i> (serie en el 9143: <span class="ict-mono">${esc(k.ref_serie || '—')}</span>)`],
          ['Certificado', pat ? `${esc(pat.certificado)} · ${esc(pat.laboratorio || '')}` : ''], ['Vigencia', pat ? `${esc(pat.fecha_cal)} a ${esc(pat.vence)}${vp.vigente === false ? ' <b>(no vigente)</b>' : ''}` : ''],
          ['U del patrón', pat ? `±${f(pat.u_k2, 3)} °C (k = 2)` : ''],
          ['Coeficientes en el 9143', vp.coeficientes ? (coef.coinciden === true ? 'Coinciden con el certificado (R0, α, δ, β)' : coef.coinciden === false ? '<b>NO coinciden con el certificado</b>' : 'Sin certificado para comparar') : ''],
          ['Estación', `${esc(paq.estacion || '')}${paq.version_estacion ? ' · v' + esc(paq.version_estacion) : ''}`]])}</dl>
      </section>
      <section class="ict-graf"><h3>Desviación de la indicación</h3>${graficaCalibracion(res)}</section>
      <section><h3>Resultados por punto</h3><table class="ict-tabla"><thead><tr><th>Consigna</th><th>Desv. subiendo</th><th>Desv. bajando</th><th>Desviación</th><th>Corrección</th>
        <th>Histéresis</th><th>Estab. 2σ (límite)</th><th>Gradiente 40 mm (límite)</th><th>U (k=2)</th><th>Exactitud</th></tr></thead><tbody>
        ${(res.puntos || []).map(p => `<tr><td>${f(p.consigna, 1)} °C</td><td>${fs(p.desviacion_sube)}</td><td>${fs(p.desviacion_baja)}</td><td><b>${fs(p.desviacion)}</b></td><td>${fs(p.correccion)}</td>
          <td>${p.histeresis != null ? f(p.histeresis, 3) : '—'}</td><td>${f(p.dos_sigma, 3)} (${f(p.lim_estabilidad, 3)}) ${p.cumple_estabilidad ? '' : '<b>✗</b>'}</td>
          <td>${p.gradiente != null ? `${fs(p.gradiente)} (±${f(p.lim_gradiente, 2)}) ${p.cumple_gradiente === false ? '<b>✗</b>' : ''}` : '—'}</td>
          <td>±${f(p.U, 3)}</td><td>${SI_NO(p.cumple_exactitud)}</td></tr>`).join('')}
      </tbody></table>
      <div class="ict-tenue ict-conf">Desviación = indicación del pozo − temperatura de la referencia en la zona de medición (fondo del agujero). Corrección = −desviación.
        Histéresis máxima: ${res.criterios?.histeresis_max != null ? f(res.criterios.histeresis_max, 3) : '—'} °C (límite ${res.criterios?.lim_histeresis ?? 0.03} °C) ${SI_NO(res.criterios?.histeresis)}.</div></section>
      <section class="ict-graf"><h3>Temperaturas durante la calibración</h3>${tiempo}</section>
      ${peor ? `<section><h3>Presupuesto de incertidumbre (punto de mayor U: ${f(peor.consigna, 0)} °C)</h3><table class="ict-tabla ict-rev"><thead><tr><th>Fuente</th><th>Detalle</th><th>u (°C)</th></tr></thead><tbody>
        ${(peor.presupuesto || []).map(c => `<tr><td>${esc(c.fuente)}</td><td>${esc(c.detalle)}</td><td>${f(c.u, 4)}</td></tr>`).join('')}
        <tr><td><b>Incertidumbre combinada u<sub>c</sub></b></td><td></td><td><b>${f(peor.u_c, 4)}</b></td></tr><tr><td><b>Expandida U (k = 2)</b></td><td></td><td><b>±${f(peor.U, 3)}</b></td></tr></tbody></table></section>` : ''}
      <section><h3>Constantes del 9143 (como se encontraron; no se modificaron)</h3><table class="ict-tabla ict-rev"><tbody>
        ${[['TEMP 1 / 2 / 3', [k.temp1, k.temp2, k.temp3]], ['GRAD 1 / 2 / 3', [k.grad1, k.grad2, k.grad3]], ['REF1C0 / REF1C100 (CH1)', [k.ref1c0, k.ref1c100]],
          ['Fecha de calibración (bloque / lectora)', [k.cal_date_unit, k.cal_date_mod]], ['Sonda en el 9143: R0 / α / δ / β', [k.ref_r0, k.ref_alfa, k.ref_delta, k.ref_beta]]]
          .map(([a, vs]) => `<tr><td>${a}</td><td class="ict-mono">${vs.map(v => v == null ? '—' : esc(v)).join(' · ')}</td></tr>`).join('')}</tbody></table></section>
      <section class="ict-obs-sec"><h3>Limitaciones y regla de decisión</h3><div class="ict-obs">${(res.limitaciones || []).map(x => '• ' + esc(x)).join('<br>')}<br>• ${esc(res.regla_decision || '')}</div></section>
      ${cfg.notas ? `<section class="ict-obs-sec"><h3>Observaciones del técnico</h3><div class="ict-obs">${esc(cfg.notas)}</div></section>` : ''}
      <section class="ict-obs-sec"><h3>Revisión del ingeniero</h3><div class="ict-obs">${revision}</div></section>
      <section class="ict-firmas"><div class="ict-firma"><div class="ict-firma-espacio"></div><div class="ict-firma-linea"></div><b>Firma del ingeniero a cargo</b>
        <div>${revisado && ex.revisor ? esc(ex.revisor) : 'Nombre: ______________________________'}</div>
        <div class="ict-tenue">${revisado ? `${ex.estado === 'aprobada' ? 'Aprobada' : 'Rechazada'} en el sistema el ${fecha(ex.revisada)}` : 'Fecha: ____________'}</div></div></section>
      <footer class="ict-pie"><div class="ict-pie-marca">COOPELESCA R.L. · Generación</div>Calibración interna, trazable mediante el certificado del patrón; no es una calibración acreditada.
        Incertidumbre expandida con k = 2 (GUM, JCGM 100; modelo EURAMET cg-13).${ex.hash ? `<br>Huella SHA-256 de los datos: <span class="ict-mono">${esc(ex.hash)}</span>` : ''}<br>Id de la calibración: <span class="ict-mono">${esc(paq.id || '')}</span></footer>
    </article>`;
  }

  /* ---------- Impresión / PDF: se abre una ventana solo con el informe ---------- */
  function imprimir(pq, ex, render = html) {
    const w = window.open('', '_blank');
    if (!w) { alert('El navegador bloqueó la ventana del informe. Permita las ventanas emergentes para este sitio.'); return; }
    // Base = la carpeta de la página que imprime (Estación: «/»; Calibraciones dentro del portal: «/ct/»), para que «comun/…» (logo) se encuentre.
    w.document.write(`<!doctype html><html lang="es"><head><meta charset="utf-8"><base href="${new URL('.', location.href).href}"><title>Informe ${esc(ex?.tag || (render === html ? 'prueba' : 'calibración del pozo'))} ${esc((pq.inicio || '').slice(0, 10))}</title>
      <style>${CSS}body{margin:0;background:#fff}@page{size:A4;margin:12mm}</style></head><body>${render(pq, ex)}</body></html>`);
    w.document.close(); w.focus();
    // Se imprime cuando terminaron de cargar el logo y las fotos de la ficha (si no, el PDF puede salir sin ellas).
    const ir = () => setTimeout(() => w.print(), 200);
    Promise.all([...w.document.images].map(i => i.complete ? null : new Promise(r => { i.onload = i.onerror = r; }))).then(ir);
  }

  const CSS = `
  .ict{--verde:#007F3D;--azul:#005CAA;background:#fff;color:#111;font:13px/1.45 "Segoe UI",system-ui,sans-serif;padding:22px 26px;border-radius:8px;max-width:1000px;margin:0 auto;color-scheme:light}
  .ict *{box-sizing:border-box}.ict h3{font-size:11px;text-transform:uppercase;letter-spacing:.06em;color:var(--verde);margin:0 0 6px;font-weight:700;border-left:3px solid var(--azul);padding-left:7px}
  .ict section{margin-top:14px;break-inside:avoid}.ict-mono{font-family:ui-monospace,"Cascadia Mono",Consolas,monospace}.ict-tenue{color:#777}
  .ict-cab{display:flex;justify-content:space-between;align-items:center;gap:20px;padding-bottom:10px}
  .ict-logo{height:46px;width:auto;display:block}.ict-cab-der{text-align:right}
  .ict-titulo{font-size:19px;font-weight:700;color:var(--azul)}.ict-sub{color:#333;font-weight:600}.ict-emisor{font-size:11.5px;color:#666}
  .ict-franja{display:flex;height:5px;border-radius:3px;overflow:hidden}.ict-franja i{flex:3;background:var(--verde)}.ict-franja i+i{flex:1;background:var(--azul)}
  .ict-firmas{display:flex;justify-content:flex-start;margin-top:22px;text-align:left;font-size:12px;break-inside:avoid}
  .ict-firma{width:min(380px,100%)}.ict-firma-espacio{height:70px}
  .ict-firma-linea{border-top:1px solid #333;margin:0 0 6px}
  .ict-pie-marca{color:var(--verde);font-weight:700;letter-spacing:.04em;margin-bottom:3px}
  .ict-aviso{margin-top:10px;padding:6px 10px;border-radius:6px;font-weight:600;font-size:12px}.ict-aviso.sim{background:#efe7ff;color:#5b21b6}
  .ict-veredicto{display:flex;align-items:center;gap:16px;flex-wrap:wrap;padding:10px 14px;border-radius:8px;border:1px solid #ddd}
  .ict-veredicto.ok{background:#e9f7ef;border-color:#9fd8b6}.ict-veredicto.err{background:#fdecea;border-color:#f1a9a3}
  .ict-ver-txt{font-size:20px;font-weight:800;letter-spacing:.03em}.ict-veredicto.ok .ict-ver-txt{color:#16834a}.ict-veredicto.err .ict-ver-txt{color:#c0322f}
  .ict-ver-det{color:#333;display:flex;gap:10px;align-items:center;flex-wrap:wrap}
  .ict-datos{display:grid;grid-template-columns:1fr 1fr;gap:6px 24px}.ict-datos dl{display:grid;grid-template-columns:max-content 1fr;gap:3px 12px;margin:0}
  .ict-datos dt{color:#666}.ict-datos dd{margin:0}
  .ict-kpis{display:grid;grid-template-columns:repeat(5,1fr);gap:8px}.ict-kpis div{border:1px solid #e2e2e2;border-radius:6px;padding:6px 10px}
  .ict-kpis span{display:block;font-size:11px;color:#666}.ict-kpis b{font-size:15px;font-variant-numeric:tabular-nums}
  .ict-svg{width:100%;height:auto;display:block;max-height:300px}.ict-svg text{font-size:12px;fill:#555}
  .ict-ejes line{stroke:#e6e6e6}.ict-cero{stroke:#999;stroke-width:1}.ict-eje-tit{fill:#444!important}
  .ict-l-bloque{fill:none;stroke:#2563eb;stroke-width:2}.ict-l-sp{fill:none;stroke:#888;stroke-width:1.3;stroke-dasharray:5 4}
  .ict-l-ref{fill:none;stroke:#7c3aed;stroke-width:1.6}.ict-l-sen{fill:none;stroke:#db2777;stroke-width:1.6}
  .ict-ventana{fill:#16834a;opacity:.09}.ict-ventana-txt{fill:#16834a!important;font-weight:600}
  .ict-tol{fill:#e5f5ec}.ict-tol-borde{fill:none;stroke:#16834a;stroke-dasharray:5 4}.ict-l-error{fill:none;stroke:#2563eb;stroke-width:2}
  .ict-u{stroke:#2563eb;stroke-width:1.6}.ict-pt{fill:#2563eb}.ict-pt.no{fill:#c0322f}.ict-pt.baja{fill:#fff;stroke:#2563eb;stroke-width:2}
  .ict-pt-txt{font-size:11px!important;fill:#333!important}.ict-nota-graf{font-size:11px!important;fill:#16834a!important}
  .ict-leyenda{display:flex;flex-wrap:wrap;gap:4px 16px;font-size:11px;color:#555;margin-top:4px}.ict-leyenda i{display:inline-block;width:16px;height:3px;vertical-align:middle;margin-right:5px;border-radius:2px}
  i.ict-l-bloque{background:#2563eb}i.ict-l-sp{background:#888}i.ict-l-ref{background:#7c3aed}i.ict-l-sen{background:#db2777}i.ict-l-ventana{background:#16834a;opacity:.3;height:9px}
  i.ict-l-tolb{background:#bfe6cf;height:9px}i.ict-l-err{background:#2563eb}i.ict-l-no{background:#c0322f;width:9px;height:9px;border-radius:50%}i.ict-l-pt{background:#2563eb;width:9px;height:9px;border-radius:50%}i.ict-l-baja{border:2px solid #2563eb;width:9px;height:9px;border-radius:50%;background:#fff}
  .ict-tabla{width:100%;border-collapse:collapse;font-size:12px}.ict-tabla th,.ict-tabla td{padding:4px 6px;border-bottom:1px solid #e6e6e6;text-align:right;white-space:nowrap}
  .ict-tabla th{font-size:10px;text-transform:uppercase;color:#333!important;font-weight:700;background:#eef3f0!important;border-bottom:1px solid #c9d8cf}
  .ict-tabla td{background:#fff;color:#111}.ict-tabla th:nth-child(2),.ict-tabla td:nth-child(2),.ict-tabla th:last-child,.ict-tabla td:last-child{text-align:left}
  .ict-chip{display:inline-block;padding:1px 8px;border-radius:999px;font-size:11px;border:1px solid #ccc;color:#333;background:#fff}
  .ict-chip.ok{background:#e5f5ec;color:#16834a;border-color:transparent}.ict-chip.err{background:#fce9e8;color:#c0322f;border-color:transparent}
  .ict-chip.warn{background:#fdf1dc;color:#a86400;border-color:transparent}.ict-chip.sim{background:#efe7ff;color:#5b21b6;border-color:transparent}
  .ict-obs{border:1px solid #e2e2e2;border-radius:6px;padding:8px 10px;min-height:34px;white-space:pre-wrap}
  .ict-pie{margin-top:22px;border-top:2px solid var(--verde);padding-top:8px;font-size:10.5px;color:#666;word-break:break-all}
  .ict-vacio{padding:14px;text-align:center;color:#888}
  .ict-ficha-grid{display:grid;grid-template-columns:minmax(0,1fr) minmax(0,1.2fr);gap:14px;align-items:start}
  .ict-rev{margin-bottom:6px}.ict-rev td{text-align:left!important}.ict-conf{font-size:11.5px;margin-top:4px}
  .ict-fotos{display:grid;grid-template-columns:repeat(auto-fit,minmax(140px,1fr));gap:8px}.ict-fotos img{width:100%;max-height:220px;object-fit:contain;border:1px solid #e2e2e2;border-radius:6px;background:#fafafa}
  @media (max-width:720px){.ict-ficha-grid{grid-template-columns:1fr}}
  .ict.ict-mini{max-width:none;padding:12px 16px;margin:0}.ict-mini .ict-graf{margin-top:0}
  .ict-mini-kpis{margin-top:0}.ict-mini-pie{font-size:11.5px;margin:6px 0 12px}
  .ict-kpis .ict-kpi-ok{background:#e9f7ef;border-color:#9fd8b6}.ict-kpis .ict-kpi-ok b{color:#16834a}
  .ict-kpis .ict-kpi-err{background:#fdecea;border-color:#f1a9a3}.ict-kpis .ict-kpi-err b{color:#c0322f}
  .ict-mini-graf{display:grid;grid-template-columns:minmax(0,1fr) minmax(0,1fr);gap:18px}
  @media (max-width:900px){.ict-mini-graf{grid-template-columns:minmax(0,1fr)}}
  @media (max-width:720px){.ict{padding:14px}.ict-datos{grid-template-columns:1fr}.ict-kpis{grid-template-columns:repeat(2,1fr)}.ict-cab{flex-direction:column;align-items:flex-start}.ict-cab-der{text-align:left}.ict-firmas{gap:16px}}
  @media print{.ict{padding:0;max-width:none;border-radius:0}}`;
  let estilosPuestos = false;
  function estilos() {
    if (estilosPuestos || typeof document === 'undefined' || !document.head) return;
    const st = document.createElement('style'); st.id = 'gestorct-informe-css'; st.textContent = CSS; document.head.appendChild(st); estilosPuestos = true;
  }

  window.GestorCTInforme = { html, imprimir, resumen, compacto, htmlCalibracion, imprimirCalibracion: (p, e) => imprimir(p, e, htmlCalibracion), version: '1.3' };
})();
