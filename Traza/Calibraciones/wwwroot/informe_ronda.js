/* Gestor CT · informe general de una ronda. Lo usan la página de admins (#/ronda/<id>) y la copia que el servidor guarda
   al cerrar la ronda (datos\reportes\<central>\<ronda>\Informe general de la ronda.html): los dos se ven igual.
   SOLO pruebas APROBADAS por el ingeniero: las realizadas que esperan revisión, las rechazadas y las descartadas no aparecen.
   Uso: GestorCTInformeRonda.html(datos de /api/rondas/<id>/informe, { logo, enlace: prueba => url o null })            */
(function () {
  'use strict';
  const esc = v => String(v ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const ok = v => v !== null && v !== undefined && v !== '' && isFinite(+v);
  const f3 = v => ok(v) ? (+v).toFixed(3) : '—';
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
    const ia = ORDEN.indexOf(alc), io = ORDEN.indexOf(obj);
    return chip(alc, ia < 0 || (io >= 0 && ia > io) ? 'err' : io >= 0 ? 'ok' : '');
  };

  function html(d, opc = {}) {
    estilos();
    const r = d.ronda, s = d.resumen, enlace = opc.enlace || (() => null);
    const porTag = new Map();
    for (const p of d.pruebas) { const k = p.tid || '—'; (porTag.get(k) || porTag.set(k, []).get(k)).push(p); }
    const aplican = d.tags.filter(t => +t.aplica === 1), noAplican = d.tags.filter(t => +t.aplica !== 1);
    // Pruebas aprobadas de tags que hoy no están en la lista (p. ej., ronda puntual cambiada): igual se muestran.
    const extra = [...porTag.keys()].filter(k => !d.tags.some(t => t.tid === k)).map(k => ({ tid: k, tag: porTag.get(k)[0].tag_nombre || 'Prueba libre', descripcion: porTag.get(k)[0].tag_descripcion, aplica: 1 }));
    const pct = s.tags ? Math.round(100 * s.aprobados / s.tags) : 0;
    const filas = [...aplican, ...extra].map(t => {
      const ps = porTag.get(t.tid) || [];
      const celTag = n => `<td rowspan="${n}" class="irn-tag"><b class="irn-mono">${esc(t.tag)}</b>${t.descripcion ? `<div class="irn-sub">${esc(t.descripcion)}</div>` : ''}</td>`;
      if (!ps.length) return `<tr class="irn-falta">${celTag(1)}<td colspan="8"><span class="irn-sub">Sin prueba aprobada en esta ronda</span></td></tr>`;
      return ps.map((p, i) => {
        const [rt, rc] = RES[p.resultado] || [p.resultado || '—', ''];
        const url = enlace(p);
        // Observaciones de la prueba (las que escribió el técnico al enviarla) y las de la revisión del ingeniero.
        const obs = [p.notas, p.observaciones].filter(x => x && String(x).trim());
        return `<tr>${i === 0 ? celTag(ps.length) : ''}
          <td>${esc(p.sensor_modelo || '—')}<div class="irn-sub irn-mono">${esc(p.sensor_serie || '')}</div></td>
          <td>${url ? `<a href="${esc(url)}">${dia(p.inicio)}</a>` : dia(p.inicio)}<div class="irn-sub">${esc(TIPO[p.tipo] || p.tipo)}${p.momento ? ' · ' + esc(MOMENTO[p.momento] || p.momento) : ''}</div>
            ${+p.simulada ? chip('Simulada', 'sim') : ''}${+p.fuera_ronda ? chip('Fuera de ronda', 'warn') : ''}</td>
          <td class="irn-clase">${esc(p.clase_objetivo || '—')}</td>
          <td class="irn-clase">${claseChip(p.clase_alcanzada, p.clase_objetivo)}</td>
          <td>${chip(rt, rc)}</td>
          <td class="irn-num">${f3(p.error_max)}</td><td class="irn-num">${f3(p.u_max)}</td>
          <td class="irn-obs">${obs.map(esc).join('<hr class="irn-sep">') || '<span class="irn-sub">—</span>'}</td></tr>`;
      }).join('');
    }).join('');
    return `<div class="irn">
      <div class="irn-cab">
        <div>${opc.logo ? `<img class="irn-logo" src="${esc(opc.logo)}" alt="Coopelesca Electricidad">` : ''}
          <h1>Informe general de ronda</h1>
          <div class="irn-titulo">${esc(r.nombre)}</div>
          <div class="irn-sub">Central <b>${esc(r.central)}</b> · Ronda ${r.tipo === 'puntual' ? 'puntual' : 'completa'} · ${dia(r.inicio)} – ${dia(r.fin)} · ${esc(EST[r.estado] || r.estado)}</div>
</div>
        <div class="irn-der"><b>COOPELESCA R.L.</b><div class="irn-sub">Generación · Unidad de Automatización</div><div class="irn-sub">Emitido: ${fecha(d.generado)}</div></div>
      </div>
      <div class="irn-franja"><i></i><i></i></div>
      <div class="irn-aviso">Solo se incluyen las pruebas <b>aprobadas</b> por el ingeniero. Las pruebas realizadas que esperan revisión, las rechazadas y las descartadas no aparecen.${d.simuladas_cuentan ? ' <b>Modo práctica:</b> también cuentan las pruebas simuladas aprobadas (marcadas).' : ''}</div>
      <div class="irn-kpis">
        <div><b>${s.tags}</b><span>Tags de la ronda</span></div>
        <div class="ok"><b>${s.aprobados}</b><span>Con prueba aprobada</span></div>
        <div class="${s.sin_aprobar ? 'warn' : ''}"><b>${s.sin_aprobar}</b><span>Sin prueba aprobada</span></div>
        <div class="ok"><b>${s.cumplen}</b><span>Cumplen</span></div>
        <div class="${s.no_cumplen ? 'err' : ''}"><b>${s.no_cumplen}</b><span>No cumplen</span></div>
        <div><b>${pct}%</b><span>Avance aprobado</span></div>
      </div>
      <div class="irn-barra"><i style="width:${pct}%"></i></div>
      <h3>Tags y pruebas aprobadas</h3>
      <table class="irn-tabla"><thead><tr><th>Tag</th><th>Sensor</th><th>Prueba</th><th title="Clase IEC 60751 del sensor (la que se exige en la prueba)">Clase del sensor</th>
        <th title="Peor clase IEC 60751 que alcanzó la prueba en sus puntos">Clase alcanzada</th><th>Resultado</th><th>|Error| máx. (°C)</th><th>U máx. k=2 (°C)</th><th>Observaciones</th></tr></thead>
        <tbody>${filas || '<tr><td colspan="9" class="irn-sub">La ronda no tiene tags.</td></tr>'}</tbody></table>
      <div class="irn-nota">Clases IEC 60751 (tolerancia a una temperatura t en °C): AA ±(0,10 + 0,0017·|t|) · A ±(0,15 + 0,002·|t|) · B ±(0,30 + 0,005·|t|) · C ±(0,60 + 0,01·|t|). Estándar (interna Coopelesca, menos exigente que C) ±(1,0 + 0,015·|t|).
        «Clase alcanzada» es la peor de los puntos de la prueba.</div>
      ${noAplican.length ? `<h3>Tags que no se calibran (${noAplican.length})</h3><table class="irn-tabla"><tbody>${noAplican.map(t => `<tr><td class="irn-mono">${esc(t.tag)}</td><td>${esc(t.motivo_no_aplica || '')}</td></tr>`).join('')}</tbody></table>` : ''}
      <div class="irn-firmas"><div class="irn-firma"><div class="irn-firma-linea"></div><b>Firma del ingeniero a cargo</b>
        <div>${d.firma && d.firma.nombre ? esc(d.firma.nombre) : 'Nombre: ______________________________'}</div>
        <div class="irn-sub">Fecha: ${dia((d.firma && d.firma.fecha) || d.generado)}</div></div></div>
      <div class="irn-pie">Gestor de Calibraciones de Temperatura (Gestor CT) · Tolerancias según IEC 60751 · Incertidumbre expandida con k = 2 (GUM, JCGM 100).
        Cada prueba aprobada queda registrada con usuario, fecha y huella SHA-256 de los datos; su informe completo está en la carpeta de la ronda.</div>
    </div>`;
  }

  const CSS = `
  .irn{--verde:#007F3D;--azul:#005CAA;background:#fff;color:#111;font:13px/1.45 "Segoe UI",system-ui,sans-serif;padding:22px 26px;border-radius:8px;max-width:1100px;margin:0 auto;color-scheme:light}
  .irn *{box-sizing:border-box}.irn h1{font-size:13px;text-transform:uppercase;letter-spacing:.08em;color:var(--verde);margin:8px 0 2px}
  .irn h3{font-size:11px;text-transform:uppercase;letter-spacing:.06em;color:var(--verde);margin:18px 0 6px;font-weight:700;border-left:3px solid var(--azul);padding-left:7px}
  .irn-titulo{font-size:20px;font-weight:700}.irn-sub{color:#666;font-size:11.5px}.irn-mono{font-family:Consolas,monospace}
  .irn-cab{display:flex;justify-content:space-between;gap:16px;align-items:flex-start}.irn-der{text-align:right}.irn-logo{height:46px;width:auto;display:block}
  .irn-franja{display:flex;height:5px;border-radius:3px;overflow:hidden;margin:10px 0}.irn-franja i{flex:3;background:var(--verde)}.irn-franja i+i{flex:1;background:var(--azul)}
  .irn-aviso{background:#f3f7f5;border:1px solid #d7e6dd;border-radius:6px;padding:6px 10px;font-size:12px;margin-bottom:10px}
  .irn-kpis{display:grid;grid-template-columns:repeat(6,1fr);gap:8px}.irn-kpis div{border:1px solid #e2e2e2;border-radius:6px;padding:6px 8px;text-align:center}
  .irn-kpis b{display:block;font-size:20px}.irn-kpis span{font-size:10.5px;color:#666;text-transform:uppercase;letter-spacing:.03em}
  .irn-kpis .ok{background:#e9f7ef;border-color:#9fd8b6}.irn-kpis .ok b{color:#16834a}.irn-kpis .warn{background:#fdf6e7;border-color:#f0d49a}.irn-kpis .warn b{color:#a86400}
  .irn-kpis .err{background:#fdecea;border-color:#f1a9a3}.irn-kpis .err b{color:#c0322f}
  .irn-barra{height:8px;background:#eee;border-radius:4px;overflow:hidden;margin:8px 0 4px}.irn-barra i{display:block;height:100%;background:#16834a}
  .irn-tabla{width:100%;border-collapse:collapse;font-size:12px}.irn-tabla th,.irn-tabla td{padding:5px 6px;border-bottom:1px solid #e6e6e6;text-align:left;vertical-align:top}
  .irn-tabla th{font-size:10px;text-transform:uppercase;color:#555;font-weight:600;background:#f3f6f4!important}
  .irn-tabla td{background:#fff;color:#111}.irn-falta td{background:#fffaf0!important}.irn-num{text-align:right!important;font-variant-numeric:tabular-nums}
  .irn-clase{text-align:center!important;font-weight:600}.irn-sep{border:0;border-top:1px dashed #ddd;margin:4px 0}
  .irn-nota{font-size:10.5px;color:#666;margin-top:6px}
  .irn-tag{border-right:1px solid #eee}.irn-falta td{background:#fffaf0}.irn-obs{max-width:220px;white-space:pre-wrap}
  .irn-chip{display:inline-block;padding:1px 8px;border-radius:999px;font-size:11px;border:1px solid #ccc;color:#333;background:#fff;margin:1px 2px 1px 0}
  .irn-chip.ok{background:#e5f5ec;color:#16834a;border-color:transparent}.irn-chip.err{background:#fce9e8;color:#c0322f;border-color:transparent}
  .irn-chip.warn{background:#fdf1dc;color:#a86400;border-color:transparent}.irn-chip.sim{background:#efe7ff;color:#5b21b6;border-color:transparent}
  .irn a{color:var(--azul)}.irn-firmas{display:flex;gap:60px;margin-top:34px;break-inside:avoid}
  .irn-firma{width:min(380px,100%);padding-top:60px}.irn-firma-linea{border-top:1px solid #333;margin:0 0 6px}
  .irn-pie{margin-top:22px;border-top:2px solid var(--verde);padding-top:8px;font-size:10.5px;color:#666}
  @media screen and (max-width:760px){.irn{padding:14px}.irn-kpis{grid-template-columns:repeat(2,1fr)}.irn-cab{flex-direction:column}.irn-der{text-align:left}.irn-tabla{display:block;overflow-x:auto}}
  @media print{.irn{padding:0;max-width:none;border-radius:0;font-size:11.5px}.irn tr{break-inside:avoid}.irn-tabla{font-size:10.5px}.irn-tabla th,.irn-tabla td{padding:4px 5px}.irn-obs{max-width:none}.irn-kpis b{font-size:17px}}`;
  let puestos = false;
  function estilos() {
    if (puestos || typeof document === 'undefined' || !document.head) return;
    const st = document.createElement('style'); st.textContent = CSS; document.head.appendChild(st); puestos = true;
  }
  window.GestorCTInformeRonda = { html, version: '1.0' };
})();
