/* Gestor CP · informes de verificación de presión (fase 4). Un solo formato para la página, la impresión y el PDF del servidor.
   Mismo aspecto que el informe de temperatura (GestorCT\Comun\informe.js): logo, franja verde y azul, secciones numeradas, firma.
   Entradas:
     GestorCPInforme.prueba(d, ex)  d = lo que da GET /cp/api/pruebas/{id} (prueba, puntos, presostato, sensor, config, patrones, ficha, notas, fotos)
                                    ex = { logo, foto(n) → url, emitido }
     GestorCPInforme.ronda(d, ex)   d = lo que da GET /cp/api/rondas/{id}/informe.json (ronda, tags, pruebas aprobadas con su detalle, indicadores)
                                    ex = { logo, firma: { nombre, cuenta } | null, emitido }                                                    */
(function () {
  'use strict';
  const esc = v => String(v ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const num = v => (v === null || v === undefined || v === '' || !isFinite(+v)) ? null : +v;
  const f = (v, d = 3) => num(v) === null ? '—' : (+v).toFixed(d);
  const fs = (v, d = 3) => num(v) === null ? '—' : ((+v > 0 ? '+' : '') + (+v).toFixed(d));
  const fecha = iso => iso ? new Date(iso).toLocaleString('es-CR', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: false }) : '—';
  const dia = iso => { if (!iso) return '—'; const d = iso.length === 10 ? new Date(iso + 'T12:00:00') : new Date(iso); return d.toLocaleDateString('es-CR', { day: '2-digit', month: '2-digit', year: 'numeric' }); };
  const FASE = { verificacion: 'Verificación', as_found: 'As-found (como se encontró)', as_left: 'As-left (como se dejó)' };
  const TIPO = { transmisor: 'Transmisor 4-20 mA', presostato: 'Presostato' };
  const TIPO_PAT = { calibrador: 'Calibrador', modulo_presion: 'Módulo de presión', bomba: 'Bomba', manometro: 'Manómetro', otro: 'Otro' };
  const sensorTxt = s => [s?.marca, s?.modelo].filter(Boolean).join(' ') || 'Sin marca ni modelo';
  const ticks = (a, b, n) => {
    if (!(b > a)) return [a];
    const p = Math.pow(10, Math.floor(Math.log10((b - a) / n))); const s = [1, 2, 2.5, 5, 10].map(k => k * p).find(k => (b - a) / k <= n) || 10 * p;
    const r = []; for (let v = Math.ceil(a / s - 1e-9) * s; v <= b + 1e-9; v += s) r.push(+v.toFixed(6)); return r;
  };
  const chipRes = r => r === 'cumple' ? '<span class="ict-chip ok">Cumple</span>' : r === 'no_cumple' ? '<span class="ict-chip err">No cumple</span>' : r ? `<span class="ict-chip">${esc(r)}</span>` : '—';
  const kv = filas => filas.filter(([, v]) => v !== null && v !== undefined && v !== '').map(([k, v]) => `<dt>${k}</dt><dd>${v}</dd>`).join('');

  /* ---------- Gráfica del transmisor: error (% del alcance) en cada punto nominal, con la banda de tolerancia ---------- */
  function graficaError(puntos, tol, o = {}) {
    const ps = (puntos || []).filter(p => num(p.error_pct) !== null && num(p.nominal_pct) !== null);
    if (!ps.length) return '<div class="ict-vacio">Sin puntos para graficar.</div>';
    const W = o.W || 900, H = o.H || 240, m = { l: 52, r: 14, t: 14, b: 32 };
    const t = num(tol);
    let y1 = Math.max(...ps.map(p => Math.abs(+p.error_pct)), t || 0) * 1.25 || 0.1; const y0 = -y1;
    const X = v => m.l + v / 100 * (W - m.l - m.r), Y = v => m.t + (y1 - v) / (y1 - y0) * (H - m.t - m.b);
    const serie = (sent, cls) => {
      const s = ps.filter(p => (p.sentido || 'sube') === sent);
      if (!s.length) return '';
      const linea = s.length > 1 ? `<polyline class="icp-l-${cls}" points="${s.map(p => `${X(+p.nominal_pct).toFixed(1)},${Y(+p.error_pct).toFixed(1)}`).join(' ')}"/>` : '';
      return linea + s.map(p => `<circle class="icp-pt ${cls}${p.cumple === 0 || p.cumple === false ? ' no' : ''}" cx="${X(+p.nominal_pct).toFixed(1)}" cy="${Y(+p.error_pct).toFixed(1)}" r="${o.W ? 3.2 : 4.2}"/>`).join('');
    };
    const yt = ticks(y0, y1, o.ny || 6), xt = [0, 25, 50, 75, 100];
    return `<svg class="ict-svg" viewBox="0 0 ${W} ${H}" role="img" aria-label="Error del transmisor en cada punto">
      ${t ? `<rect class="ict-tol" x="${m.l}" y="${Y(t)}" width="${W - m.l - m.r}" height="${Y(-t) - Y(t)}"/>
        <line class="ict-tol-borde" x1="${m.l}" x2="${W - m.r}" y1="${Y(t)}" y2="${Y(t)}"/><line class="ict-tol-borde" x1="${m.l}" x2="${W - m.r}" y1="${Y(-t)}" y2="${Y(-t)}"/>` : ''}
      <g class="ict-ejes">${yt.map(v => `<line x1="${m.l}" x2="${W - m.r}" y1="${Y(v)}" y2="${Y(v)}"/><text x="${m.l - 6}" y="${Y(v) + 4}" text-anchor="end">${v}</text>`).join('')}
        ${xt.map(v => `<text x="${X(v)}" y="${H - m.b + 16}" text-anchor="middle">${v} %</text>`).join('')}</g>
      <line class="ict-cero" x1="${m.l}" x2="${W - m.r}" y1="${Y(0)}" y2="${Y(0)}"/>
      <text class="ict-eje-tit" transform="translate(12 ${(H - m.b) / 2}) rotate(-90)" text-anchor="middle">Error (% del alcance)</text>
      ${serie('sube', 'sube')}${serie('baja', 'baja')}
    </svg>
    ${o.sinLeyenda ? '' : `<div class="ict-leyenda"><span><i class="icp-i-sube"></i>Subiendo</span><span><i class="icp-i-baja"></i>Bajando</span>${t ? `<span><i class="ict-l-tolb"></i>Tolerancia ±${f(t, 2)} % del alcance</span>` : ''}<span><i class="ict-l-no"></i>Punto fuera de tolerancia</span><span class="ict-tenue">Eje horizontal: punto nominal (% del rango)</span></div>`}`;
  }

  /* ---------- Gráfica del transmisor (10-12-2026): corriente medida contra la presión aplicada, con la recta ideal 4-20 mA ---------- */
  function graficaCurva(puntos, s, o = {}) {
    const mn = num(s?.rango_min), mx = num(s?.rango_max);
    const ps = (puntos || []).filter(p => num(p.presion) !== null && num(p.salida) !== null);
    if (!ps.length || mn === null || mx === null || !(mx > mn)) return '';
    const W = o.W || 900, H = o.H || 300, m = { l: 52, r: 14, t: 14, b: 36 };
    const x0 = Math.min(mn, ...ps.map(p => +p.presion)), x1 = Math.max(mx, ...ps.map(p => +p.presion));
    const y0 = Math.min(4, ...ps.map(p => +p.salida)) - 0.5, y1 = Math.max(20, ...ps.map(p => +p.salida)) + 0.5;
    const X = v => m.l + (v - x0) / (x1 - x0) * (W - m.l - m.r), Y = v => m.t + (y1 - v) / (y1 - y0) * (H - m.t - m.b);
    const serie = (sent, cls) => {
      const q = ps.filter(p => (p.sentido || 'sube') === sent);
      if (!q.length) return '';
      const linea = q.length > 1 ? `<polyline class="icp-l-${cls}" points="${q.map(p => `${X(+p.presion).toFixed(1)},${Y(+p.salida).toFixed(1)}`).join(' ')}"/>` : '';
      return linea + q.map(p => `<circle class="icp-pt ${cls}${p.cumple === 0 || p.cumple === false ? ' no' : ''}" cx="${X(+p.presion).toFixed(1)}" cy="${Y(+p.salida).toFixed(1)}" r="4.2"><title>${f(p.presion, 3)} bar → ${f(p.salida, 3)} mA</title></circle>`).join('');
    };
    const xt = ticks(x0, x1, 8), yt = ticks(y0, y1, 6);
    return `<svg class="ict-svg icp-curva" viewBox="0 0 ${W} ${H}" role="img" aria-label="Corriente medida contra la presión aplicada">
      <g class="ict-ejes">${yt.map(v => `<line x1="${m.l}" x2="${W - m.r}" y1="${Y(v)}" y2="${Y(v)}"/><text x="${m.l - 6}" y="${Y(v) + 4}" text-anchor="end">${v}</text>`).join('')}
        ${xt.map(v => `<line x1="${X(v)}" x2="${X(v)}" y1="${m.t}" y2="${H - m.b}"/><text x="${X(v)}" y="${H - m.b + 16}" text-anchor="middle">${v}</text>`).join('')}</g>
      <line class="icp-ideal" x1="${X(mn)}" y1="${Y(4)}" x2="${X(mx)}" y2="${Y(20)}"/>
      <text class="ict-eje-tit" transform="translate(12 ${(H - m.b) / 2}) rotate(-90)" text-anchor="middle">Corriente (mA)</text>
      <text class="ict-eje-tit" x="${(W + m.l) / 2}" y="${H - 4}" text-anchor="middle">Presión aplicada (${esc(s.unidad || 'bar')})</text>
      ${serie('sube', 'sube')}${serie('baja', 'baja')}
    </svg>
    <div class="ict-leyenda"><span><i class="icp-i-ideal"></i>Salida ideal: 4 mA en ${f(mn, 2)} y 20 mA en ${f(mx, 2)} ${esc(s.unidad || 'bar')}</span><span><i class="icp-i-sube"></i>Subiendo</span><span><i class="icp-i-baja"></i>Bajando</span><span><i class="ict-l-no"></i>Punto fuera de tolerancia</span></div>`;
  }

  /* ---------- Gráfica del presostato: escala de presión con el punto de disparo ± tolerancia, el disparo y la reposición ---------- */
  function graficaPresostato(ps, o = {}) {
    if (!ps || num(ps.punto_disparo) === null) return '';
    const vals = [ps.punto_disparo, ps.disparo, ps.reposicion].map(num).filter(v => v !== null);
    const t = num(ps.tolerancia) || 0;
    let a = Math.min(...vals, ps.punto_disparo - t), b = Math.max(...vals, ps.punto_disparo + t);
    const mg = Math.max((b - a) * 0.25, 0.2); a -= mg; b += mg;
    // 15-12-2026: los textos ya no se montan (p. ej. «Reposición 5.400» y «Ajuste 5.500» muy juntos). Cada texto va en la primera
    // franja libre: arriba o abajo de la escala, y si hace falta en una segunda franja más alejada; nunca se sale de los bordes.
    const W = o.W || 900, H = 132, m = { l: 20, r: 20 }, yb = 58;
    const X = v => m.l + (v - a) / (b - a) * (W - m.l - m.r);
    const FRANJAS = { a1: yb - 22, a2: yb - 40, b1: yb + 30, b2: yb + 48 };
    const ocupado = { a1: [], a2: [], b1: [], b2: [] };
    const marcas = [[ps.punto_disparo, 'sp', 'Ajuste', true], [ps.disparo, 'disp', 'Disparo', false], [ps.reposicion, 'rep', 'Reposición', true]]
      .filter(x => num(x[0]) !== null);
    const textos = marcas.map(([v, cls, txt, arriba]) => {
      const etiqueta = `${txt} ${f(v, 3)}`, ancho = etiqueta.length * 7 + 10;
      // Centrado en la marca, pero corrido hacia adentro si se saldría del dibujo.
      const x0 = Math.min(Math.max(X(v) - ancho / 2, 2), W - 2 - ancho), x1 = x0 + ancho;
      const orden = arriba ? ['a1', 'b1', 'a2', 'b2'] : ['b1', 'a1', 'b2', 'a2'];
      const fr = orden.find(k => ocupado[k].every(([p, q]) => x1 <= p || x0 >= q)) || orden[0];
      ocupado[fr].push([x0, x1]);
      return `<text class="icp-m-txt ${cls}" x="${(x0 + x1) / 2}" y="${FRANJAS[fr]}" text-anchor="middle">${etiqueta}</text>`;
    });
    const marca = (v, cls) => `<line class="icp-m ${cls}" x1="${X(v)}" x2="${X(v)}" y1="${yb - 16}" y2="${yb + 16}"/>`;
    return `<svg class="ict-svg" viewBox="0 0 ${W} ${H}" role="img" aria-label="Disparo y reposición del presostato">
      ${t ? `<rect class="ict-tol" x="${X(ps.punto_disparo - t)}" y="${yb - 10}" width="${X(ps.punto_disparo + t) - X(ps.punto_disparo - t)}" height="20"/>` : ''}
      <line class="icp-eje" x1="${m.l}" x2="${W - m.r}" y1="${yb}" y2="${yb}"/>
      ${ticks(a, b, 8).map(v => `<line class="icp-eje" x1="${X(v)}" x2="${X(v)}" y1="${yb - 3}" y2="${yb + 3}"/><text class="icp-tick" x="${X(v)}" y="${H - 4}" text-anchor="middle">${v}</text>`).join('')}
      ${marcas.map(([v, cls]) => marca(v, cls)).join('')}${textos.join('')}
    </svg>
    <div class="ict-leyenda"><span><i class="ict-l-tolb"></i>Punto de disparo ± tolerancia (${f(ps.punto_disparo, 3)} ± ${f(t, 3)} bar)</span><span><i class="icp-i-disp"></i>Disparo medido</span><span><i class="icp-i-rep"></i>Reposición medida</span><span class="ict-tenue">Escala en bar</span></div>`;
  }

  /* ---------- Resumen de un transmisor ---------- */
  function resumenTransmisor(d) {
    const ps = (d.puntos || []).filter(p => num(p.error_pct) !== null);
    if (!ps.length) return null;
    const peor = ps.reduce((a, p) => Math.abs(p.error_pct) > Math.abs(a.error_pct) ? p : a);
    return { n: ps.length, fuera: ps.filter(p => p.cumple === 0 || p.cumple === false).length, max: +peor.error_pct, maxBar: num(peor.error_unid),
      hist: num(d.prueba.histeresis_max_pct), tol: num(ps[0].tolerancia_pct) };
  }
  const ESTADO = { recibida: 'Pendiente de revisión por el ingeniero.', simulada: 'Prueba simulada: sin validez metrológica.',
    borrador: 'Informe preliminar de la Estación: la prueba todavía no se revisa en TRAZA.' };
  const revisionTxt = p => p.estado === 'aprobada' || p.estado === 'rechazada'
    ? `<b>${p.estado === 'aprobada' ? 'Aprobada' : 'Rechazada'}</b> por ${esc(p.revisor_nombre || p.revisor || '—')} el ${fecha(p.revisada)}.${p.observaciones ? `<div class="ict-obs">${esc(p.observaciones)}</div>` : ''}`
    : (ESTADO[p.estado] || esc(p.estado)) + (p.observaciones ? `<div class="ict-obs">${esc(p.observaciones)}</div>` : '');
  const encabezado = (titulo, meta, ex) => `<header class="ict-cab2">
      ${ex.logo ? `<img class="ict-logo" src="${ex.logo}" alt="Coopelesca Electricidad">` : '<b>COOPELESCA</b>'}
      <div class="ict-doc"><div class="ict-doc-tipo">${titulo}</div><div class="ict-doc-emisor">Generación · Unidad de Automatización</div><div class="ict-doc-meta">${meta}</div></div>
    </header><div class="ict-franja"><i></i><i></i></div>`;

  /* ---------- Informe de una prueba ---------- */
  function prueba(d, ex = {}) {
    estilos();
    const p = d.prueba, s = d.sensor || {}, cfg = d.config || {}, eq = d.equipo || {}, ps = d.presostato;
    const r = p.tipo === 'transmisor' ? resumenTransmisor(d) : null;
    const veredicto = p.resultado === 'cumple' ? ['Cumple', 'ok'] : p.resultado === 'no_cumple' ? ['No cumple', 'err'] : ['Sin veredicto', ''];
    const fotos = (d.fotos || []).map(x => ({ x, u: ex.foto ? ex.foto(x.n) : '' })).filter(o => o.u);
    const rango = num(s.rango_min) !== null && num(s.rango_max) !== null ? `${+s.rango_min} a ${+s.rango_max} ${esc(s.unidad || 'bar')}` : null;
    const ronda = p.ronda_id ? `${esc(p.ronda_nombre || '#' + p.ronda_id)}${p.ronda_auto ? ' <span class="ict-tenue">(por fecha)</span>' : ''}`
      : p.fuera_ronda ? `Fuera de ronda${p.motivo_fuera_ronda ? ' · ' + esc(p.motivo_fuera_ronda) : ''}` : '—';
    const pats = Array.isArray(d.patrones) ? d.patrones : [];
    return `<article class="ict">
      ${encabezado('Informe de verificación de presión', `Prueba <span class="ict-mono">${esc((p.id || '').slice(0, 8).toUpperCase())}</span> · ${fecha(p.inicio)}${p.rev > 0 ? ` · revisión ${p.rev}` : ''}`, ex)}
      ${p.simulada ? '<div class="ict-aviso sim">PRUEBA SIMULADA (modo práctica de la Estación): sin validez metrológica.</div>' : ''}
      <section class="ict-id">
        <div class="ict-id-izq">
          <div class="ict-eti">Instrumento verificado</div>
          <div class="ict-id-tag ict-mono">${esc(p.tag_nombre || 'Sin tag')}</div>
          <div class="ict-id-desc">${[cfg.configuracion_cp?.descripcion && esc(cfg.configuracion_cp.descripcion), p.central && 'Central ' + esc(p.central), cfg.configuracion_cp?.unidad_gen && esc(cfg.configuracion_cp.unidad_gen), p.tid && `<span class="ict-mono">${esc(p.tid)}</span>`].filter(Boolean).join(' · ')}</div>
        </div>
        <div class="ict-res ${veredicto[1]}">
          <div class="ict-eti">Resultado</div>
          <div class="ict-res-txt">${veredicto[0]}</div>
          <div class="ict-res-det">${esc(TIPO[p.tipo] || p.tipo)} · ${esc(FASE[p.fase] || p.fase)}</div>
        </div>
      </section>
      <section><h3>Datos de la prueba</h3><div class="ict-bloques">
        <div class="ict-bloque"><div class="ict-bloque-tit">Sensor</div><dl>${kv([
          ['Modelo', esc(sensorTxt(s))], ['Serie', s.serie ? `<span class="ict-mono">${esc(s.serie)}</span>` : '<span class="ict-tenue">Sin serie</span>'],
          ['Rango', rango], ['Salida', esc(s.salida || '')],
          ['Tolerancia', p.tipo === 'transmisor' ? (num(cfg.tolerancia_pct) !== null ? `±${f(cfg.tolerancia_pct, 2)} % del alcance` : '—') : ps ? `±${f(ps.tolerancia, 3)} bar en el disparo` : ''],
          ['Ajustable', s.ajustable ? 'Sí (as-found / as-left)' : 'No: solo se verifica']])}</dl></div>
        <div class="ict-bloque"><div class="ict-bloque-tit">Prueba</div><dl>${kv([
          ['Tipo', `${esc(TIPO[p.tipo] || p.tipo)}${p.n_puntos ? ` · ${p.n_puntos} puntos` : ''}`], ['Fase', esc(FASE[p.fase] || p.fase)],
          ['Ronda', ronda], ['Fecha', fecha(p.inicio)], ['Técnico', esc(p.tecnico_nombre || p.tecnico || '—')],
          ['Captura', cfg.captura === 'automatica' || cfg.captura === '754' ? 'Leída del 754' : 'Manual (lectura del 754)']])}</dl></div>
        <div class="ict-bloque"><div class="ict-bloque-tit">Patrones y equipo</div><dl>${kv([
          ['Calibrador', `${esc([eq.fabricante, eq.modelo].filter(Boolean).join(' ') || '—')}${eq.serie ? ` · serie ${esc(eq.serie)}` : ''}`],
          ['Patrones', pats.length ? pats.map(x => `${esc(TIPO_PAT[x.tipo] || x.tipo || '')} ${esc([x.marca, x.modelo].filter(Boolean).join(' '))} · serie ${esc(x.serie || '—')}${x.certificado ? ` · cert. ${esc(x.certificado)}` : ''}${x.vence ? ` · vence ${dia(x.vence)}` : ''}`).join('<br>') : '<span class="ict-tenue">No se registraron</span>'],
          ['Tarea en el 754', cfg.tarea_754 ? `<span class="ict-mono">${esc(cfg.tarea_754)}</span>` : ''],
          ['Estación', `${esc(p.estacion || '')}${p.version_estacion ? ' · v' + esc(p.version_estacion) : ''}`]])}</dl></div>
      </div></section>
      ${r ? `<section><h3>Resumen de resultados</h3><div class="ict-resumen">
        <div><span>Error máximo</span><b>${fs(r.max, 3)} %</b></div>
        <div><span>Error máximo (bar)</span><b>${fs(r.maxBar, 4)}</b></div>
        <div><span>Histéresis máxima</span><b>${r.hist === null ? '—' : f(r.hist, 3) + ' %'}</b></div>
        <div><span>Tolerancia</span><b>±${f(r.tol, 2)} %</b></div>
        <div><span>Puntos fuera</span><b>${r.fuera} de ${r.n}</b></div></div></section>` : ''}
      ${ps ? `<section><h3>Resumen de resultados</h3><div class="ict-resumen">
        <div><span>Punto de disparo</span><b>${f(ps.punto_disparo, 3)} bar</b></div>
        <div><span>Disparo medido</span><b>${f(ps.disparo, 3)} bar</b></div>
        <div><span>Error del disparo</span><b>${fs(ps.error_disparo, 3)} bar</b></div>
        <div><span>Reposición</span><b>${f(ps.reposicion, 3)} bar</b></div>
        <div><span>Banda muerta</span><b>${f(ps.banda_muerta, 3)} bar</b></div></div></section>` : ''}
      ${d.ficha ? `<section class="ict-ficha"><h3>Ficha del sensor (antes de la prueba)</h3><div class="ict-ficha-grid">
        <div class="ict-obs">${esc(d.ficha.observaciones || 'Sin observaciones.')}</div>
        ${fotos.length ? `<div class="ict-fotos">${fotos.map(o => `<img src="${o.u}" alt="Foto ${o.x.n} del sensor">`).join('')}</div>` : '<div class="ict-tenue">Sin fotos.</div>'}</div></section>` : ''}
      ${p.tipo === 'transmisor' ? `${graficaCurva(d.puntos, s) ? `<section class="ict-graf"><h3>Respuesta del transmisor</h3>${graficaCurva(d.puntos, s)}</section>` : ''}
      <section class="ict-graf"><h3>Error en cada punto</h3>${graficaError(d.puntos, r?.tol)}</section>
      <section><h3>Resultados por punto</h3><table class="ict-tabla"><thead><tr><th>#</th><th>Sentido</th><th>Nominal</th><th>Presión (bar)</th><th>Esperada (mA)</th><th>Medida (mA)</th>
        <th>Error (% alc.)</th><th>Error (bar)</th><th>Tol. (%)</th><th>Resultado</th></tr></thead><tbody>
        ${(d.puntos || []).map(x => { const c = x.cumple === 1 || x.cumple === true ? ['Cumple', 'ok'] : x.cumple === 0 || x.cumple === false ? ['No cumple', 'err'] : ['—', ''];
          return `<tr><td>${x.n}</td><td>${x.sentido === 'baja' ? '↓ baja' : '↑ sube'}</td><td>${f(x.nominal_pct, 1)} %</td><td>${f(x.presion, 4)}</td><td>${f(x.salida_esperada, 4)}</td><td>${f(x.salida, 4)}</td>
            <td><b>${fs(x.error_pct, 3)}</b></td><td>${fs(x.error_unid, 4)}</td><td>±${f(x.tolerancia_pct, 2)}</td><td><span class="ict-chip ${c[1]}">${c[0]}</span></td></tr>`; }).join('')}
      </tbody></table></section>`
      : ps ? `<section class="ict-graf"><h3>Disparo y reposición</h3>${graficaPresostato(ps)}</section>
      <section><h3>Resultados del presostato</h3><table class="ict-tabla icp-ps"><thead><tr><th>Medición</th><th>Valor (bar)</th><th>Admitido</th><th>Resultado</th></tr></thead><tbody>
        <tr><td>Disparo (${ps.sube === 0 ? 'bajando' : 'subiendo'}, contacto ${ps.normal_cerrado === 0 ? 'normalmente abierto' : 'normalmente cerrado'})</td><td>${f(ps.disparo, 3)}</td><td>${f(ps.punto_disparo, 3)} ± ${f(ps.tolerancia, 3)}</td><td>${ps.cumple_disparo == null ? '—' : chipRes(ps.cumple_disparo ? 'cumple' : 'no_cumple')}</td></tr>
        <tr><td>Reposición</td><td>${f(ps.reposicion, 3)}</td><td>—</td><td>—</td></tr>
        <tr><td>Banda muerta (|disparo − reposición|)</td><td>${f(ps.banda_muerta, 3)}</td><td>${num(ps.banda_min) !== null || num(ps.banda_max) !== null ? `${f(ps.banda_min, 3)} a ${f(ps.banda_max, 3)}` : '—'}</td><td>${ps.cumple_banda == null ? '—' : chipRes(ps.cumple_banda ? 'cumple' : 'no_cumple')}</td></tr>
      </tbody></table></section>` : ''}
      <div class="ict-dos">
        <section class="ict-obs-sec"><h3>Observaciones del técnico</h3><div class="ict-obs">${d.notas ? esc(d.notas) : '<span class="ict-tenue">Sin observaciones.</span>'}</div></section>
        <section class="ict-obs-sec"><h3>Revisión del ingeniero</h3><div class="ict-obs">${revisionTxt(p)}</div></section>
      </div>
      <section class="ict-firmas"><div class="ict-firma"><div class="ict-firma-espacio"></div><div class="ict-firma-linea"></div>
        <b>Firma del técnico que realizó la prueba</b><div>${esc(p.tecnico_nombre || p.tecnico || 'Nombre: ______________________________')}</div>
        <div class="ict-tenue">Prueba realizada el ${fecha(p.fin || p.inicio)}</div></div></section>
      <footer class="ict-pie"><div class="ict-pie-marca">COOPELESCA R.L. · Generación</div>${p.tipo === 'transmisor'
        ? 'Salida esperada = 4 + 16·(P − mín)/(máx − mín) mA. Error en % del alcance (16 mA) y en bar; histéresis = mayor diferencia de error entre subida y bajada en el mismo punto nominal. Rango y tolerancia de la placa y la hoja técnica del sensor.'
        : 'Error del disparo = disparo medido − punto de disparo; banda muerta = |disparo − reposición|. Punto de disparo y tolerancias de la hoja técnica del presostato.'}
        ${p.hash ? `<br>Huella SHA-256 de los datos enviados por la Estación: <span class="ict-mono">${esc(p.hash)}</span>` : ''}<br>Id de la prueba: <span class="ict-mono">${esc(p.id)}</span>${ex.emitido ? ` · Informe emitido el ${fecha(ex.emitido)}` : ''}</footer>
    </article>`;
  }

  /* ---------- Informe general de una ronda: solo pruebas APROBADAS ---------- */
  const EST_TR = { pendiente: ['', 'Pendiente'], por_aprobar: ['warn', 'Por aprobar'], aprobada: ['ok', 'Aprobada'], rechazada: ['err', 'Rechazada'] };
  function ronda(d, ex = {}) {
    estilos();
    const r = d.ronda, ind = d.indicadores || {}, det = d.pruebas || {};
    const tags = d.tags || [];
    const detalle = tags.filter(t => det[t.tid]).map(t => {
      const x = det[t.tid], p = x.prueba, s = x.sensor || {}, ps = x.presostato, rs = p.tipo === 'transmisor' ? resumenTransmisor(x) : null;
      return `<section class="icp-sensor"><div class="icp-sensor-cab"><div><b class="ict-mono">${esc(t.tag)}</b> <span class="ict-tenue">${esc(t.tid)}${t.unidad_gen ? ' · ' + esc(t.unidad_gen) : ''}</span>
          <div class="ict-tenue">${esc(TIPO[p.tipo] || p.tipo)} · ${esc(sensorTxt(s))}${s.serie ? ' · serie ' + esc(s.serie) : ''}${num(s.rango_min) !== null ? ` · ${+s.rango_min} a ${+s.rango_max} bar` : ''} · ${esc(FASE[p.fase] || p.fase)} · ${fecha(p.inicio)} · ${esc(p.tecnico_nombre || p.tecnico)}</div></div>
          ${chipRes(p.resultado)}</div>
        ${rs ? `<div class="icp-mini"><div>${graficaError(x.puntos, rs.tol, { W: 520, H: 170, ny: 4, sinLeyenda: true })}</div>
          <table class="ict-tabla"><thead><tr><th>Nominal</th><th>Sentido</th><th>Error (%)</th></tr></thead><tbody>${(x.puntos || []).map(q => `<tr><td>${f(q.nominal_pct, 0)} %</td><td>${q.sentido === 'baja' ? '↓' : '↑'}</td><td class="${q.cumple === 0 ? 'icp-mal' : ''}">${fs(q.error_pct, 3)}</td></tr>`).join('')}</tbody></table></div>
          <div class="ict-tenue">Error máximo ${fs(rs.max, 3)} % · histéresis ${rs.hist === null ? '—' : f(rs.hist, 3) + ' %'} · tolerancia ±${f(rs.tol, 2)} % del alcance</div>`
        : ps ? `<div class="ict-tenue">Disparo ${f(ps.disparo, 3)} bar (ajuste ${f(ps.punto_disparo, 3)} ± ${f(ps.tolerancia, 3)}) · error ${fs(ps.error_disparo, 3)} bar · reposición ${f(ps.reposicion, 3)} bar · banda muerta ${f(ps.banda_muerta, 3)} bar</div>` : ''}
        <div class="ict-tenue">Aprobada por ${esc(p.revisor_nombre || p.revisor || '—')} el ${fecha(p.revisada)}${p.observaciones ? ' · ' + esc(p.observaciones) : ''} · prueba <span class="ict-mono">${esc(p.id.slice(0, 8).toUpperCase())}</span></div></section>`;
    }).join('');
    const firma = ex.firma;
    return `<article class="ict">
      ${encabezado('Informe general de verificación de presión', `Ronda <b>${esc(r.central)}${r.unidad_gen ? ' ' + esc(String(r.unidad_gen).split(',').join(' + ')) : ''} · ${esc(r.nombre)}</b> · emitido el ${fecha(ex.emitido || new Date().toISOString())}`, ex)}
      <section><h3>Parámetros de la ronda</h3><div class="ict-bloques icp-dos">
        <div class="ict-bloque"><dl>${kv([['Central', esc(r.central)], ['Alcance', `${r.tipo === 'puntual' ? 'Puntual (tags elegidos)' : 'Completa'} · ${r.unidad_gen ? 'unidad ' + esc(String(r.unidad_gen).split(',').join(' + ')) : 'toda la central'}`],
          ['Fechas', `${dia(r.inicio)} al ${dia(r.fin)}`], ['Estado', r.estado === 'cerrada' ? `Cerrada${r.cerrada_en ? ' el ' + fecha(r.cerrada_en) : ''}` : esc({ en_curso: 'En curso', atrasada: 'Atrasada', programada: 'Programada' }[r.estado] || r.estado)]])}</dl></div>
        <div class="ict-bloque"><dl>${kv([['Técnicos', esc((r.tecnicos || []).join(', ') || 'Todos')], ['Notas', esc(r.notas || '')], ['Magnitud', 'Presión (transmisores en bar y presostatos)']])}</dl></div>
      </div></section>
      <section><h3>Indicadores</h3><div class="ict-resumen">
        <div><span>Tags de presión</span><b>${ind.tags ?? tags.length}</b></div>
        <div><span>Con prueba aprobada</span><b>${ind.aprobados ?? 0}</b></div>
        <div><span>Cumplen</span><b class="icp-ok">${ind.cumplen ?? 0}</b></div>
        <div><span>No cumplen</span><b class="${ind.no_cumplen ? 'icp-mal' : ''}">${ind.no_cumplen ?? 0}</b></div>
        <div><span>Sin prueba aprobada</span><b>${(ind.tags ?? tags.length) - (ind.aprobados ?? 0)}</b></div></div>
        ${ind.por_aprobar ? `<div class="ict-tenue" style="margin-top:4px">${ind.por_aprobar} tag(s) con pruebas realizadas que esperan la revisión del ingeniero: no se incluyen en este informe.</div>` : ''}</section>
      <section><h3>Resultados por tag</h3><table class="ict-tabla icp-tags"><thead><tr><th>Tag</th><th>Unidad</th><th>Tipo</th><th>Sensor</th><th>En la ronda</th><th>Resultado</th><th>Error máx.</th></tr></thead><tbody>
        ${tags.map(t => { const x = det[t.tid], e = EST_TR[t.estado_ronda] || ['', t.estado_ronda];
          return `<tr><td class="ict-mono">${esc(t.tag)}</td><td>${esc(t.unidad_gen || '')}</td><td>${t.clase === 'transmisor' ? 'Transmisor' : 'Presostato'}</td>
            <td>${t.con_sensor ? esc([t.sensor_marca, t.sensor_modelo].filter(Boolean).join(' ') || '—') + (t.sensor_serie ? ' · ' + esc(t.sensor_serie) : '') : '<span class="ict-tenue">sin sensor</span>'}</td>
            <td><span class="ict-chip ${e[0]}">${e[1]}</span></td><td>${x ? chipRes(x.prueba.resultado) : '—'}</td>
            <td>${x && num(x.prueba.error_max_pct) !== null ? fs(x.prueba.error_max_pct, 3) + ' %' : x?.presostato ? fs(x.presostato.error_disparo, 3) + ' bar' : '—'}</td></tr>`; }).join('')
          || '<tr><td colspan="7" class="ict-vacio">La ronda no abarca tags de presión.</td></tr>'}
      </tbody></table></section>
      ${detalle ? `<section class="icp-detalle"><h3>Detalle por sensor (pruebas aprobadas)</h3>${detalle}</section>` : ''}
      <section class="ict-firmas"><div class="ict-firma"><div class="ict-firma-espacio"></div><div class="ict-firma-linea"></div>
        <b>Firma del ingeniero a cargo</b><div>${firma ? esc(firma.nombre || firma.cuenta) : 'Nombre: ______________________________'}</div>
        <div class="ict-tenue">Fecha: ${firma ? dia(ex.emitido || new Date().toISOString()) : '____________'}</div></div></section>
      <footer class="ict-pie"><div class="ict-pie-marca">COOPELESCA R.L. · Generación</div>Solo se incluyen las pruebas aprobadas por un ingeniero; de cada tag, la más reciente de la ronda.
        Transmisores: error en % del alcance contra la tolerancia de placa; presostatos: error del disparo y banda muerta. Generado por TRAZA · Gestor de Verificaciones de Presión.</footer>
    </article>`;
  }

  /* ---------- Estilos: los del informe de temperatura (clases ict-) y lo propio de presión (icp-) ---------- */
  const CSS = `
  .ict{--verde:#007F3D;--azul:#005CAA;background:#fff;color:#111;font:12.5px/1.4 "Segoe UI",system-ui,sans-serif;padding:16px 20px;border-radius:8px;max-width:1000px;margin:0 auto;color-scheme:light;-webkit-print-color-adjust:exact;print-color-adjust:exact}
  .ict *{box-sizing:border-box;-webkit-print-color-adjust:exact;print-color-adjust:exact}
  .ict h3{font-size:10.5px;text-transform:uppercase;letter-spacing:.09em;color:#1f3b2f;margin:0 0 5px;font-weight:700;padding-bottom:3px;border-bottom:1px solid #d9e2dd}
  .ict{counter-reset:ict-sec}.ict h3{counter-increment:ict-sec}.ict h3::before{content:counter(ict-sec) ". ";color:var(--verde)}
  .ict-dos{display:grid;grid-template-columns:minmax(0,1fr) minmax(0,1fr);gap:12px}.ict-dos>section{margin-top:10px}
  .ict-cab2{display:flex;justify-content:space-between;align-items:flex-end;gap:20px;padding-bottom:8px}
  .ict-doc{text-align:right}.ict-doc-tipo{font-size:17px;font-weight:700;color:#14213d}
  .ict-doc-emisor,.ict-doc-meta{font-size:11.5px;color:#5b6470;margin-top:2px}
  .ict-eti{font-size:9.5px;text-transform:uppercase;letter-spacing:.1em;color:#6b7480;font-weight:600}
  .ict-id{display:grid;grid-template-columns:minmax(0,1fr) auto;gap:16px;align-items:stretch;margin-top:10px}
  .ict-id-tag{font-size:18px;font-weight:700;color:#0f1b2d;margin:2px 0 3px;word-break:break-all}.ict-id-desc{color:#3d4652}
  .ict-res{min-width:170px;border:1px solid #d6dbe0;border-left-width:4px;border-radius:6px;padding:8px 14px;display:flex;flex-direction:column;justify-content:center}
  .ict-res-txt{font-size:16px;font-weight:700;margin:2px 0 1px}.ict-res-det{font-size:11px;color:#5b6470}
  .ict-res.ok{border-left-color:#16834a}.ict-res.ok .ict-res-txt{color:#16834a}.ict-res.err{border-left-color:#c0322f}.ict-res.err .ict-res-txt{color:#b42a27}
  .ict-bloques{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:10px}.ict-bloques.icp-dos{grid-template-columns:repeat(2,minmax(0,1fr))}
  .ict-bloque{border:1px solid #e1e5e9;border-radius:6px;padding:6px 10px;background:#fbfcfc}
  .ict-bloque-tit{font-size:9.5px;text-transform:uppercase;letter-spacing:.1em;color:#6b7480;font-weight:700;margin-bottom:5px}
  .ict-bloque dl{display:grid;grid-template-columns:max-content minmax(0,1fr);gap:2px 10px;margin:0;font-size:12px}.ict-bloque dt{color:#6b7480}.ict-bloque dd{margin:0;color:#14181f;overflow-wrap:anywhere;min-width:0}
  .ict-resumen{display:grid;grid-template-columns:repeat(5,minmax(0,1fr));border:1px solid #e1e5e9;border-radius:6px}
  .ict-resumen div{padding:5px 10px}.ict-resumen div+div{border-left:1px solid #e1e5e9}
  .ict-resumen span{display:block;font-size:10.5px;color:#6b7480}.ict-resumen b{font-size:14px;font-variant-numeric:tabular-nums;color:#14181f}
  .ict section{margin-top:10px;break-inside:avoid}.ict-mono{font-family:ui-monospace,"Cascadia Mono",Consolas,monospace}.ict-tenue{color:#777}
  .ict-logo{height:40px;width:auto;display:block}
  .ict-franja{display:flex;height:5px;border-radius:3px;overflow:hidden}.ict-franja i{flex:3;background:var(--verde)}.ict-franja i+i{flex:1;background:var(--azul)}
  .ict-firmas{display:flex;margin-top:12px;font-size:12px;break-inside:avoid}.ict-firma{width:min(380px,100%)}.ict-firma-espacio{height:48px}.ict-firma-linea{border-top:1px solid #333;margin:0 0 6px}
  .ict-pie-marca{color:var(--verde);font-weight:700;letter-spacing:.04em;margin-bottom:3px}
  .ict-aviso{margin-top:10px;padding:6px 10px;border-radius:6px;font-weight:600;font-size:12px}.ict-aviso.sim{background:#efe7ff;color:#5b21b6}
  .ict-svg{width:100%;height:auto;display:block;max-height:240px}.ict-svg text{font-size:12px;fill:#555}
  .ict-ejes line{stroke:#e6e6e6}.ict-cero{stroke:#999;stroke-width:1}.ict-eje-tit{fill:#444!important}
  .ict-tol{fill:#e5f5ec}.ict-tol-borde{fill:none;stroke:#16834a;stroke-dasharray:5 4}
  .ict-leyenda{display:flex;flex-wrap:wrap;gap:4px 16px;font-size:11px;color:#555;margin-top:4px}.ict-leyenda i{display:inline-block;width:16px;height:3px;vertical-align:middle;margin-right:5px;border-radius:2px}
  i.ict-l-tolb{background:#bfe6cf;height:9px}i.ict-l-no{background:#c0322f;width:9px;height:9px;border-radius:50%}
  .ict-tabla{width:100%;border-collapse:collapse;font-size:12px}.ict-tabla th,.ict-tabla td{padding:3px 6px;border-bottom:1px solid #e6e6e6;text-align:right;white-space:nowrap}
  .ict-tabla th{font-size:10px;text-transform:uppercase;color:#333;font-weight:700;background:#eef3f0;border-bottom:1px solid #c9d8cf}
  .ict-tabla td{background:#fff;color:#111}.ict-tabla th:nth-child(2),.ict-tabla td:nth-child(2),.ict-tabla th:last-child,.ict-tabla td:last-child{text-align:left}
  .ict-chip{display:inline-block;padding:1px 8px;border-radius:999px;font-size:11px;border:1px solid #ccc;color:#333;background:#fff}
  .ict-chip.ok{background:#e5f5ec;color:#16834a;border-color:transparent}.ict-chip.err{background:#fce9e8;color:#c0322f;border-color:transparent}
  .ict-chip.warn{background:#fdf1dc;color:#a86400;border-color:transparent}
  .ict-obs{border:1px solid #e2e2e2;border-radius:6px;padding:6px 9px;min-height:28px;white-space:pre-wrap}
  .ict-pie{margin-top:14px;border-top:1px solid #c9d3cd;padding-top:8px;font-size:10px;color:#6b7480;overflow-wrap:anywhere}
  .ict-vacio{padding:14px;text-align:center;color:#888}
  .ict-ficha-grid{display:grid;grid-template-columns:minmax(0,1fr) minmax(0,1.2fr);gap:14px;align-items:start}
  .ict-fotos{display:grid;grid-template-columns:repeat(auto-fit,minmax(140px,1fr));gap:8px}.ict-fotos img{width:100%;max-height:170px;object-fit:contain;border:1px solid #e2e2e2;border-radius:6px;background:#fafafa}
  .icp-l-sube{fill:none;stroke:#2563eb;stroke-width:1.8}.icp-l-baja{fill:none;stroke:#2563eb;stroke-width:1.4;stroke-dasharray:5 4}
  .icp-pt{stroke:#2563eb;stroke-width:2}.icp-pt.sube{fill:#2563eb}.icp-pt.baja{fill:#fff}.icp-pt.no{stroke:#c0322f}.icp-pt.sube.no{fill:#c0322f}
  i.icp-i-sube{background:#2563eb;width:9px;height:9px;border-radius:50%}i.icp-i-baja{border:2px solid #2563eb;width:9px;height:9px;border-radius:50%;background:#fff}
  .icp-ideal{stroke:#16834a;stroke-width:1.6;stroke-dasharray:6 4}.icp-i-ideal{border-top:2px dashed #16834a;width:16px;height:0}.icp-curva{max-height:300px}
  .icp-eje{stroke:#888;stroke-width:1.2}.icp-tick{font-size:11px!important}
  .icp-m{stroke-width:2.4}.icp-m.sp{stroke:#16834a;stroke-dasharray:4 3}.icp-m.disp{stroke:#2563eb}.icp-m.rep{stroke:#db2777}
  .icp-m-txt{font-size:11.5px!important;font-weight:600}.icp-m-txt.sp{fill:#16834a!important}.icp-m-txt.disp{fill:#2563eb!important}.icp-m-txt.rep{fill:#db2777!important}
  i.icp-i-disp{background:#2563eb}i.icp-i-rep{background:#db2777}
  .icp-ps td,.icp-ps th,.icp-tags td,.icp-tags th{text-align:left}
  .icp-ok{color:#16834a!important}.icp-mal{color:#c0322f!important;font-weight:700}
  .icp-sensor{border:1px solid #e1e5e9;border-radius:6px;padding:8px 10px;margin-top:8px;break-inside:avoid}
  .icp-sensor-cab{display:flex;justify-content:space-between;gap:12px;align-items:flex-start;margin-bottom:4px}
  .icp-mini{display:grid;grid-template-columns:minmax(0,1.6fr) minmax(0,1fr);gap:12px;align-items:start}.icp-mini .ict-tabla{font-size:11px}.icp-mini .ict-tabla td:nth-child(2),.icp-mini .ict-tabla th:nth-child(2){text-align:center}.icp-mini .ict-tabla td:last-child,.icp-mini .ict-tabla th:last-child{text-align:right}
  .icp-detalle>h3{break-after:avoid}
  @media screen and (max-width:820px){.ict-bloques,.ict-bloques.icp-dos,.icp-mini,.ict-dos,.ict-ficha-grid{grid-template-columns:1fr}.ict-resumen{grid-template-columns:repeat(2,1fr)}.ict-resumen div+div{border-left:0}.ict-id{grid-template-columns:1fr}.ict-cab2{flex-direction:column;align-items:flex-start}.ict-doc{text-align:left}}
  @media print{.ict{padding:0;max-width:none;border-radius:0}}`;
  let puestos = false;
  function estilos() {
    if (puestos || typeof document === 'undefined' || !document.head) return;
    const st = document.createElement('style'); st.id = 'gestorcp-informe-css'; st.textContent = CSS; document.head.appendChild(st); puestos = true;
  }

  /* Imprimir (o guardar en PDF desde el navegador) el informe de una prueba en una ventana aparte, como el de temperatura. */
  function imprimir(d, ex = {}) {
    const w = window.open('', '_blank');
    if (!w) { alert('El navegador bloqueó la ventana del informe. Permita las ventanas emergentes para este sitio.'); return; }
    w.document.write(`<!doctype html><html lang="es"><head><meta charset="utf-8"><base href="${location.origin}/"><title>Informe ${esc(d.prueba?.tag_nombre || 'prueba')}</title>
      <style>${CSS}body{margin:0;background:#fff}@page{size:A4;margin:12mm}</style></head><body>${prueba(d, ex)}</body></html>`);
    w.document.close(); w.focus();
    const ir = () => setTimeout(() => w.print(), 200);
    Promise.all([...w.document.images].map(i => i.complete ? null : new Promise(r => { i.onload = i.onerror = r; }))).then(ir);
  }

  window.GestorCPInforme = { prueba, ronda, graficaError, graficaCurva, graficaPresostato, estilos, imprimir, version: '1.2' };
})();
