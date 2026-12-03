/* Gestor CT · informe general de una ronda. Lo usan la página de admins (#/ronda/<id>) y la copia que el servidor guarda
   al cerrar la ronda (datos\reportes\<central>\<ronda>\Informe general de la ronda.html): los dos se ven igual.
   SOLO pruebas APROBADAS por el ingeniero: las realizadas que esperan revisión, las rechazadas y las descartadas no aparecen.
   Estructura (2.0, 01-12-2026): primera página = parámetros de la ronda, indicadores y resultados por tag (con la firma);
   páginas siguientes = una ficha por sensor, dos por página, con sus gráficas pequeñas (de comun/informe.js) y sus puntos.
   Uso: GestorCTInformeRonda.html(datos de /api/rondas/<id>/informe, { logo, enlace: prueba => url o null })            */
(function () {
  'use strict';
  const esc = v => String(v ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const ok = v => v !== null && v !== undefined && v !== '' && isFinite(+v);
  const f3 = v => ok(v) ? (+v).toFixed(3) : '—';
  const f1 = v => ok(v) ? (+v).toFixed(1) : '—';
  const fs3 = v => ok(v) ? (+v >= 0 ? '+' : '') + (+v).toFixed(3) : '—';
  const fecha = iso => iso ? new Date(iso).toLocaleString('es-CR', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: false }) : '—';
  const dia = iso => { if (!iso) return '—'; const d = iso.length === 10 ? new Date(iso + 'T12:00:00') : new Date(iso); return d.toLocaleDateString('es-CR', { day: '2-digit', month: '2-digit', year: 'numeric' }); };
  const TIPO = { multipunto: 'Multipunto', punto_unico: 'Punto único', histeresis: 'Histéresis' };
  const MOMENTO = { as_found: 'As-found', as_left: 'As-left' };
  const RES = { cumple: ['Cumple', 'ok'], no_cumple: ['No cumple', 'err'], sin_veredicto: ['Sin veredicto', 'warn'] };
  const EST = { programada: 'Programada', en_curso: 'En curso', atrasada: 'Atrasada', cerrada: 'Cerrada' };
  const chip = (txt, cls) => `<span class="irn-chip ${cls || ''}">${esc(txt)}</span>`;
  // Clase alcanzada: verde si es igual o mejor que la del sensor, rojo si es peor (o fuera de clase).
  const ORDEN = ['AA', 'A', 'B', 'C', 'Estándar'];
  const claseChip = (alc, obj) => {
    if (!alc) return '<span class="irn-sub">—</span>';
    const ia = ORDEN.indexOf(alc), io = ORDEN.indexOf(obj === 'NA' ? 'C' : obj);
    return chip(alc, ia < 0 || (io >= 0 && ia > io) ? 'err' : io >= 0 ? 'ok' : '');
  };
  const kv = filas => filas.filter(([, v]) => v !== null && v !== undefined && v !== '').map(([k, v]) => `<dt>${k}</dt><dd>${v}</dd>`).join('');

  function html(d, opc = {}) {
    estilos();
    const G = window.GestorCTInforme;   // gráficas del informe de la prueba (comun/informe.js); sin él, las fichas van sin gráficas
    if (G && G.estilos) G.estilos();
    const r = d.ronda, s = d.resumen, eq = d.equipo || {}, enlace = opc.enlace || (() => null);
    const porTag = new Map();
    for (const p of d.pruebas) { const k = p.tid || '—'; (porTag.get(k) || porTag.set(k, []).get(k)).push(p); }
    const aplican = d.tags.filter(t => +t.aplica === 1), noAplican = d.tags.filter(t => +t.aplica !== 1);
    // Pruebas aprobadas de tags que hoy no están en la lista (p. ej., ronda puntual cambiada): igual se muestran.
    const extra = [...porTag.keys()].filter(k => !d.tags.some(t => t.tid === k)).map(k => ({ tid: k, tag: porTag.get(k)[0].tag_nombre || 'Prueba libre', descripcion: porTag.get(k)[0].tag_descripcion, aplica: 1 }));
    const lista = [...aplican, ...extra];
    const pct = s.tags ? Math.round(100 * s.aprobados / s.tags) : 0;

    // ---- Indicadores adicionales: peor error, mayor U y cuántas pruebas alcanzaron cada clase ----
    const ps = d.pruebas;
    const peorErr = ps.filter(p => ok(p.error_max)).sort((a, b) => b.error_max - a.error_max)[0];
    const uMax = ps.filter(p => ok(p.u_max)).reduce((m, p) => Math.max(m, +p.u_max), 0);
    const clases = [...ORDEN, 'Fuera de clase'].map(c => [c, ps.filter(p => p.clase_alcanzada === c).length]).filter(([, n]) => n > 0);
    // Clase alcanzada FRENTE a la clase de su sensor: lo bueno o malo depende de esa comparación, no de la letra
    // (un sensor clase C que alcanza C está bien). Mejor = alcanzó una clase más exigente que la suya.
    const io = p => ORDEN.indexOf(p.clase_objetivo === 'NA' ? 'C' : p.clase_objetivo);
    const ia = p => p.clase_alcanzada === 'Fuera de clase' ? 99 : ORDEN.indexOf(p.clase_alcanzada);
    const conClase = ps.filter(p => p.clase_alcanzada && io(p) >= 0);
    const frente = [['mejor', 'Mejor que su clase', conClase.filter(p => ia(p) >= 0 && ia(p) < io(p)).length],
      ['igual', 'En su clase', conClase.filter(p => ia(p) === io(p)).length],
      ['peor', 'Por debajo de su clase', conClase.filter(p => ia(p) > io(p)).length]].filter(([, , n]) => n > 0);
    const tecnicos = [...new Set(ps.map(p => p.tecnico_nombre || p.tecnico).filter(Boolean))];
    const nPruebas = s.pruebas_aprobadas ?? ps.length;

    // ---- Resultados por tag (página 1) ----
    // Los tags sin prueba aprobada no ocupan una fila cada uno: van juntos, en un bloque compacto debajo de la tabla.
    const sinPrueba = lista.filter(t => !(porTag.get(t.tid) || []).length);
    const filas = lista.filter(t => (porTag.get(t.tid) || []).length).map(t => {
      const pp = porTag.get(t.tid) || [];
      const celTag = n => `<td rowspan="${n}" class="irn-tag"><b class="irn-mono">${esc(t.tag)}</b>${t.descripcion ? `<div class="irn-sub">${esc(t.descripcion)}</div>` : ''}</td>`;
      return pp.map((p, i) => {
        const [rt, rc] = RES[p.resultado] || [p.resultado || '—', ''];
        const url = enlace(p);
        return `<tr>${i === 0 ? celTag(pp.length) : ''}
          <td>${url ? `<a href="${esc(url)}">${dia(p.inicio)}</a>` : dia(p.inicio)} <span class="irn-sub">· ${esc(TIPO[p.tipo] || p.tipo)}${p.momento ? ' · ' + esc(MOMENTO[p.momento] || p.momento) : ''}</span>
            ${+p.simulada ? chip('Simulada', 'sim') : ''}${+p.fuera_ronda ? chip('Fuera de ronda', 'warn') : ''}</td>
          <td class="irn-clase">${esc(p.clase_objetivo || '—')}</td>
          <td class="irn-clase">${claseChip(p.clase_alcanzada, p.clase_objetivo)}</td>
          <td>${chip(rt, rc)}</td>
          <td class="irn-num">${f3(p.error_max)}</td><td class="irn-num">${f3(p.u_max)}</td></tr>`;
      }).join('');
    }).join('');

    // ---- Fichas por sensor (páginas siguientes), de dos en dos: llenan la hoja y nunca queda una sola por la nota del pie ----
    const fichas = lista.flatMap(t => (porTag.get(t.tid) || []).map(p => ficha(p, t, G, enlace)));
    const hojas = []; for (let i = 0; i < fichas.length; i += 2) hojas.push(fichas.slice(i, i + 2));

    return `<div class="irn">
      <section class="irn-pag1">
      <div class="irn-cab">
        <div>${opc.logo ? `<img class="irn-logo" src="${esc(opc.logo)}" alt="Coopelesca Electricidad">` : ''}
          <h1>Informe general de ronda</h1>
          <div class="irn-titulo">${esc(r.nombre)}</div>
          <div class="irn-sub">Central <b>${esc(r.central)}</b> · Ronda ${r.tipo === 'puntual' ? 'puntual' : 'completa'} · ${dia(r.inicio)} – ${dia(r.fin)} · ${esc(EST[r.estado] || r.estado)}</div>
        </div>
        <div class="irn-der"><b>COOPELESCA R.L.</b><div class="irn-sub">Generación · Unidad de Automatización</div><div class="irn-sub">Emitido: ${fecha(d.generado)}</div></div>
      </div>
      <div class="irn-franja"><i></i><i></i></div>
      ${d.simuladas_cuentan ? '<div class="irn-aviso"><b>Modo práctica:</b> también cuentan las pruebas simuladas aprobadas (marcadas).</div>' : ''}

      <h3>1. Parámetros de la ronda</h3>
      <div class="irn-param">
        <dl>${kv([['Central', `<b>${esc(r.central)}</b>`], ['Tipo de ronda', r.tipo === 'puntual' ? `Puntual (${(r.tags || []).length} tags elegidos)` : 'Completa (todos los tags de la central)'],
          ['Periodo', `${dia(r.inicio)} – ${dia(r.fin)}`], ['Estado', esc(EST[r.estado] || r.estado)],
          ['Técnicos', esc(tecnicos.join(', ') || (r.tecnicos || []).join(', ') || '—')]])}</dl>
        <dl>${kv([['Tags que se verifican', `${s.tags}${noAplican.length ? ` <span class="irn-sub">(${noAplican.length} no se verifican)</span>` : ''}`],
          ['Pruebas aprobadas', String(nPruebas)],
          ['Patrón (pozo)', eq.modelo ? `${esc([eq.fabricante, eq.modelo].filter(Boolean).join(' '))}${eq.serie ? ' · serie ' + esc(eq.serie) : ''}` : ''],
          ['Referencia CH1', esc(eq.sonda_ref || '')],
          ['Criterio', 'Tolerancias IEC 60751 (o clase Estándar) en cada punto; la prueba cumple si todos sus puntos cumplen']])}</dl>
      </div>

      <h3>2. Indicadores</h3>
      <div class="irn-kpis">
        <div><b>${s.tags}</b><span>Tags de la ronda</span></div>
        <div class="ok"><b>${s.aprobados}</b><span>Con prueba aprobada</span></div>
        <div class="${s.sin_aprobar ? 'warn' : ''}"><b>${s.sin_aprobar}</b><span>Sin prueba aprobada</span></div>
        <div class="ok"><b>${s.cumplen}</b><span>Cumplen</span></div>
        <div class="${s.no_cumplen ? 'err' : ''}"><b>${s.no_cumplen}</b><span>No cumplen</span></div>
        <div><b>${pct}%</b><span>Avance aprobado</span></div>
      </div>
      <div class="irn-barra"><i style="width:${pct}%"></i></div>
      <div class="irn-kpis2">
        <div><span>Mayor |error| de la ronda</span><b>${peorErr ? `${f3(peorErr.error_max)} °C` : '—'}</b>${peorErr ? `<div class="irn-sub irn-mono">${esc(peorErr.tag_nombre || '')}</div>` : ''}</div>
        <div><span>Mayor U expandida (k = 2)</span><b>${uMax ? `±${f3(uMax)} °C` : '—'}</b></div>
        <div class="irn-dist"><span>Clase alcanzada frente a la clase del sensor (pruebas)</span>
          ${frente.length ? `<div class="irn-dist-barra">${frente.map(([k, txt, n]) => `<i class="f-${k}" style="flex:${n}" title="${txt}: ${n}"></i>`).join('')}</div>
            <div class="irn-dist-ley">${frente.map(([k, txt, n]) => `<span><i class="f-${k}"></i>${txt} <b>${n}</b></span>`).join('')}</div>
            <div class="irn-sub">Clases alcanzadas: ${clases.map(([c, n]) => `${esc(c)} ${n}`).join(' · ')}</div>` : '<b>—</b>'}</div>
      </div>

      <h3>3. Resultados por tag</h3>
      <table class="irn-tabla"><thead><tr><th>Tag</th><th>Prueba</th><th title="Clase del sensor (la que se exige en la prueba)">Clase del sensor</th>
        <th title="Peor clase que alcanzó la prueba en sus puntos">Clase alcanzada</th><th>Resultado</th><th>|Error| máx. (°C)</th><th>U máx. k=2 (°C)</th></tr></thead>
        <tbody>${filas || `<tr><td colspan="7" class="irn-sub">${lista.length ? 'Todavía no hay pruebas aprobadas en esta ronda.' : 'La ronda no tiene tags.'}</td></tr>`}</tbody></table>
      ${sinPrueba.length ? `<div class="irn-faltan"><b>Sin prueba aprobada (${sinPrueba.length}):</b>
        <div class="irn-faltan-lista">${sinPrueba.map(t => `<span class="irn-mono" title="${esc(t.descripcion || '')}">${esc(t.tag)}</span>`).join('')}</div></div>` : ''}
      ${noAplican.length ? `<h3>Tags que no se verifican (${noAplican.length})</h3><table class="irn-tabla"><tbody>${noAplican.map(t => `<tr><td class="irn-mono">${esc(t.tag)}</td><td>${esc(t.motivo_no_aplica || '')}</td></tr>`).join('')}</tbody></table>` : ''}
      <!-- Firma a la izquierda, con espacio arriba para firmar; la nota va al pie de la primera página -->
      <div class="irn-firmas"><div class="irn-firma"><div class="irn-firma-linea"></div><b>Firma del ingeniero a cargo</b>
        <div>${d.firma && d.firma.nombre ? esc(d.firma.nombre) : 'Nombre: ______________________________'}</div>
        <div class="irn-sub">Fecha: ${dia((d.firma && d.firma.fecha) || d.generado)}</div></div></div>
      <div class="irn-nota irn-pie1">Clases IEC 60751 (tolerancia a una temperatura t en °C): AA ±(0,10 + 0,0017·|t|) · A ±(0,15 + 0,002·|t|) · B ±(0,30 + 0,005·|t|) · C ±(0,60 + 0,01·|t|). Estándar (menos exigente que C) ±(1,0 + 0,015·|t|).
        «Clase alcanzada» es la peor de los puntos de la prueba. El detalle de cada sensor está en las páginas siguientes.
        Incertidumbre expandida con k = 2 (GUM, JCGM 100). Cada prueba aprobada queda registrada en el Gestor CT con usuario, fecha y huella SHA-256 de los datos; su informe completo está en la carpeta de la ronda.</div>
      </section>

      ${hojas.length ? hojas.map((h, i) => `<section class="irn-hoja">
        ${i === 0 ? `<h3>4. Detalle por sensor</h3><div class="irn-ley-graf"><span><i class="l-bloque"></i>Bloque</span><span><i class="l-ref"></i>Referencia (CH1)</span><span><i class="l-sen"></i>Sensor (CH2)</span>
          <span><i class="l-tol"></i>Tolerancia de la clase del sensor</span><span><i class="l-ven"></i>Registro de cada punto</span><span class="irn-sub">Eje horizontal: tiempo desde el inicio (min:s)</span></div>` : ''}
        ${h.join('')}</section>`).join('') : ''}

    </div>`;
  }

  /* Ficha de un sensor: identificación, resultado, dos gráficas pequeñas y sus puntos. */
  function ficha(p, t, G, enlace) {
    const [rt, rc] = RES[p.resultado] || [p.resultado || '—', ''];
    const url = enlace(p);
    const pts = p.puntos || [];
    const o = { W: 560, H: 350, nx: 5, ny: 5 };
    const graf = G && G.graficas && (p.muestras || []).length > 1
      ? `<div class="irn-graf"><div><div class="irn-graf-tit">Temperaturas</div>${G.graficas.tiempo(p, o)}</div><div><div class="irn-graf-tit">Error del sensor (CH2 − CH1)</div>${G.graficas.error(p, o)}</div></div>`
      : '<div class="irn-sub">Sin muestras para graficar.</div>';
    const obs = [p.notas, p.observaciones].filter(x => x && String(x).trim());
    return `<article class="irn-sensor">
      <div class="irn-s-cab">
        <div class="irn-s-id"><b class="irn-mono">${esc(t.tag)}</b>${t.descripcion ? ` <span class="irn-sub">${esc(t.descripcion)}</span>` : ''}
          <div class="irn-sub">${esc(p.sensor_modelo || 'Sensor sin modelo')}${p.sensor_serie ? ' · serie ' + esc(p.sensor_serie) : ''} · ${url ? `<a href="${esc(url)}">${fecha(p.inicio)}</a>` : fecha(p.inicio)} · ${esc(TIPO[p.tipo] || p.tipo)}${p.tecnico_nombre || p.tecnico ? ' · ' + esc(p.tecnico_nombre || p.tecnico) : ''}${+p.rev > 0 ? ' · Rev. ' + p.rev : ''}</div></div>
        <div class="irn-s-res">${chip(rt, rc)}<div class="irn-sub">Clase del sensor <b>${esc(p.clase_objetivo || '—')}</b> · alcanzada ${claseChip(p.clase_alcanzada, p.clase_objetivo)}</div>
          <div class="irn-sub">|Error| máx. <b>${f3(p.error_max)} °C</b> · U máx. ±${f3(p.u_max)} °C</div></div>
      </div>
      ${graf}
      ${pts.length ? `<table class="irn-tabla irn-pts"><thead><tr><th>P</th><th>Consigna (°C)</th><th>T ref (°C)</th><th>T sensor (°C)</th><th>Error (°C)</th><th>U k=2 (°C)</th><th>Tolerancia (°C)</th><th>Resultado</th></tr></thead><tbody>
        ${pts.map(x => { const c = x.cumple === true || x.cumple === 1 ? ['Cumple', 'ok'] : x.cumple === false || x.cumple === 0 ? ['No cumple', 'err'] : ['—', ''];
          return `<tr><td>${x.n}${x.sentido === 'baja' ? ' ↓' : ''}</td><td class="irn-num">${f1(x.consigna)}</td><td class="irn-num">${f3(x.t_ref)}</td><td class="irn-num">${f3(x.t_sen)}</td>
            <td class="irn-num"><b>${fs3(x.error)}</b></td><td class="irn-num">±${f3(x.u_exp)}</td><td class="irn-num">±${f3(x.tolerancia)}</td><td>${chip(c[0], c[1])}</td></tr>`; }).join('')}</tbody></table>` : ''}
      ${obs.length ? `<div class="irn-s-obs"><b>Observaciones:</b> ${obs.map(esc).join(' · ')}</div>` : ''}
    </article>`;
  }

  const CSS = `
  .irn{--verde:#007F3D;--azul:#005CAA;background:#fff;color:#111;font:12.5px/1.4 "Segoe UI",system-ui,sans-serif;padding:20px 24px;border-radius:8px;max-width:1100px;margin:0 auto;color-scheme:light;-webkit-print-color-adjust:exact;print-color-adjust:exact}
  .irn *{-webkit-print-color-adjust:exact;print-color-adjust:exact}
  .irn *{box-sizing:border-box}.irn h1{font-size:13px;text-transform:uppercase;letter-spacing:.08em;color:var(--verde);margin:8px 0 2px}
  .irn h3{font-size:11px;text-transform:uppercase;letter-spacing:.06em;color:var(--verde);margin:11px 0 5px;font-weight:700;border-left:3px solid var(--azul);padding-left:7px}
  .irn-titulo{font-size:20px;font-weight:700}.irn-sub{color:#666;font-size:11px}.irn-mono{font-family:Consolas,monospace}
  .irn-cab{display:flex;justify-content:space-between;gap:16px;align-items:flex-start}.irn-der{text-align:right}.irn-logo{height:42px;width:auto;display:block}
  .irn-franja{display:flex;height:5px;border-radius:3px;overflow:hidden;margin:8px 0}.irn-franja i{flex:3;background:var(--verde)}.irn-franja i+i{flex:1;background:var(--azul)}
  .irn-aviso{background:#f3f7f5;border:1px solid #d7e6dd;border-radius:6px;padding:5px 10px;font-size:11.5px;margin-bottom:4px}
  .irn-param{display:grid;grid-template-columns:1fr 1fr;gap:2px 24px;border:1px solid #e1e5e9;border-radius:6px;padding:5px 12px;background:#fbfcfc}
  .irn-param dl{display:grid;grid-template-columns:max-content minmax(0,1fr);gap:0 12px;margin:0}.irn-param dt{color:#666}.irn-param dd{margin:0}
  .irn-kpis{display:grid;grid-template-columns:repeat(6,1fr);gap:8px}.irn-kpis div{border:1px solid #e2e2e2;border-radius:6px;padding:3px 6px;text-align:center}
  .irn-kpis b{display:block;font-size:17px;line-height:1.2}.irn-kpis span{font-size:10px;color:#666;text-transform:uppercase;letter-spacing:.03em}
  .irn-kpis .ok{background:#e9f7ef;border-color:#9fd8b6}.irn-kpis .ok b{color:#16834a}.irn-kpis .warn{background:#fdf6e7;border-color:#f0d49a}.irn-kpis .warn b{color:#a86400}
  .irn-kpis .err{background:#fdecea;border-color:#f1a9a3}.irn-kpis .err b{color:#c0322f}
  .irn-barra{height:6px;background:#eee;border-radius:4px;overflow:hidden;margin:5px 0 5px}.irn-barra i{display:block;height:100%;background:#16834a}
  .irn-kpis2{display:grid;grid-template-columns:1fr 1fr 2fr;gap:8px}.irn-kpis2>div{border:1px solid #e2e2e2;border-radius:6px;padding:3px 10px}
  .irn-kpis2 span{display:block;font-size:10px;color:#666;text-transform:uppercase;letter-spacing:.03em}.irn-kpis2 b{font-size:15px}
  .irn-dist-barra{display:flex;height:12px;border-radius:3px;overflow:hidden;margin:4px 0 3px;gap:1px}.irn-dist-ley{display:flex;flex-wrap:wrap;gap:2px 12px;font-size:11px}
  .irn-dist-ley i{display:inline-block;width:9px;height:9px;border-radius:2px;margin-right:4px;vertical-align:-1px}.irn-dist-ley b{font-size:11px}
  .f-mejor{background:#0f766e}.f-igual{background:#16834a}.f-peor{background:#c0322f}
  .c-aa{background:#0f766e}.c-a{background:#16834a}.c-b{background:#65a30d}.c-c{background:#ca8a04}.c-est{background:#ea7a0c}.c-fuera{background:#c0322f}
  .irn-tabla{width:100%;border-collapse:collapse;font-size:11.5px}.irn-tabla th,.irn-tabla td{padding:4px 6px;border-bottom:1px solid #e6e6e6;text-align:left;vertical-align:top}
  .irn-tabla th{font-size:9.5px;text-transform:uppercase;color:#333!important;font-weight:700;background:#eef3f0!important}
  .irn-tabla td{background:#fff;color:#111}.irn-falta td{background:#fffaf0!important}.irn-num{text-align:right!important;font-variant-numeric:tabular-nums}
  .irn-clase{text-align:center!important;font-weight:600}
  .irn-faltan{margin-top:6px;padding:5px 9px;border:1px solid #f0e2bf;background:#fffaf0;border-radius:6px;font-size:11px;break-inside:avoid}
  .irn-faltan-lista{display:grid;grid-template-columns:repeat(4,minmax(0,1fr));gap:1px 12px;margin-top:3px;font-size:10px;color:#444}
  .irn-nota{font-size:10px;color:#666;margin-top:5px}.irn-letra{font-size:9px;color:#888}
  .irn-tag{border-right:1px solid #eee}
  .irn-chip{display:inline-block;padding:0 7px;border-radius:999px;font-size:10.5px;border:1px solid #ccc;color:#333;background:#fff;margin:1px 2px 1px 0}
  .irn-chip.ok{background:#e5f5ec;color:#16834a;border-color:transparent}.irn-chip.err{background:#fce9e8;color:#c0322f;border-color:transparent}
  .irn-chip.warn{background:#fdf1dc;color:#a86400;border-color:transparent}.irn-chip.sim{background:#efe7ff;color:#5b21b6;border-color:transparent}
  .irn a{color:var(--azul)}.irn-firmas{display:flex;justify-content:flex-start;margin-top:8px;break-inside:avoid}
  .irn-nota.irn-pie1{margin-top:14px;border-top:1px solid #d6ded9;padding-top:5px;font-size:9px;color:#777}
  .irn-cierre{display:grid;grid-template-columns:minmax(0,1.5fr) minmax(0,1fr);gap:24px;align-items:end;margin-top:6px;break-inside:avoid}.irn-cierre .irn-nota{margin-top:0}
  .irn-firma{width:min(340px,100%);padding-top:90px}.irn-firma-linea{border-top:1px solid #333;margin:0 0 6px}
  .irn-pie{margin-top:16px;border-top:2px solid var(--verde);padding-top:6px;font-size:10px;color:#666}
  /* Fichas por sensor */
  .irn-hoja{margin-top:16px}
  .irn-ley-graf{display:flex;flex-wrap:wrap;gap:2px 14px;font-size:10.5px;color:#555;margin:-2px 0 8px}.irn-ley-graf i{display:inline-block;width:14px;height:3px;vertical-align:middle;margin-right:4px;border-radius:2px}
  .irn-ley-graf .l-bloque{background:#2563eb}.irn-ley-graf .l-ref{background:#7c3aed}.irn-ley-graf .l-sen{background:#db2777}.irn-ley-graf .l-tol{background:#bfe6cf;height:8px}.irn-ley-graf .l-ven{background:#16834a;opacity:.3;height:8px}
  .irn-sensor{border:1px solid #dfe4e8;border-radius:6px;padding:7px 10px;margin-bottom:8px;break-inside:avoid}
  .irn-s-cab{display:flex;justify-content:space-between;gap:12px;align-items:flex-start;margin-bottom:4px}.irn-s-id b{font-size:13px}.irn-s-res{text-align:right;flex:0 0 auto}
  .irn-graf{display:grid;grid-template-columns:1fr 1fr;gap:10px}.irn-graf-tit{font-size:9.5px;text-transform:uppercase;letter-spacing:.05em;color:#666;font-weight:600}
  .irn-graf .ict-leyenda{display:none}.irn-graf .ict-svg{max-height:none}
  .irn-pts{margin-top:4px;font-size:10.5px}.irn-pts th,.irn-pts td{padding:2px 5px}
  .irn-s-obs{font-size:10.5px;color:#444;margin-top:4px;line-height:1.35}
  @media screen and (max-width:760px){.irn{padding:14px}.irn-kpis{grid-template-columns:repeat(2,1fr)}.irn-kpis2,.irn-param,.irn-graf{grid-template-columns:1fr}.irn-cab{flex-direction:column}.irn-der{text-align:left}.irn-tabla{display:block;overflow-x:auto}}
  @media print{.irn{padding:0;max-width:none;border-radius:0;font-size:11px}.irn tr{break-inside:avoid}.irn-tabla{font-size:10px}.irn-tabla th,.irn-tabla td{padding:3px 5px}.irn-kpis b{font-size:16px}
    .irn-pag1{break-after:page;display:flex;flex-direction:column;min-height:270mm}.irn-nota.irn-pie1{margin-top:auto}.irn-hoja{margin-top:0;break-after:page}.irn-hoja:last-of-type{break-after:auto}.irn-sensor{margin-bottom:5px;padding:5px 8px}.irn-pts th,.irn-pts td{padding:1px 4px}.irn-s-cab{margin-bottom:2px}.irn-h3-hoja{margin-top:0}}`;
  let puestos = false;
  function estilos() {
    if (puestos || typeof document === 'undefined' || !document.head) return;
    const st = document.createElement('style'); st.textContent = CSS; document.head.appendChild(st); puestos = true;
  }
  window.GestorCTInformeRonda = { html, version: '2.3' };
})();
