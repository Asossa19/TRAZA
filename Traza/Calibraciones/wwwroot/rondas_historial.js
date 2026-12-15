/* TRAZA · Pestaña «Rondas» de Verificaciones (temperatura /ct y presión /cp) · 14-12-2026.
   Historial de verificaciones como se trabaja en campo: cada ronda es un paro de una o varias unidades de una central.
   Jerarquía: Central → Año → Ronda → Unidad (U1, U2…, Comunes) → tags con su prueba en la ronda. Por año, aparte, las pruebas
   hechas fuera de ronda. Lo abierto queda en la dirección (?central=…&anios=…&abiertas=…): al volver de una prueba sigue igual.
   El mismo archivo lo usan los dos módulos; cada uno le pasa sus funciones (api, chips, textos) en «m».
   15-12-2026: los administradores agregan o quitan tags de una ronda (sin motivo). Se guarda en el calendario central de TRAZA:
   vale para temperatura y presión a la vez. Un tag con pruebas en la ronda no se quita. */
(function () {
  const NOMBRE_U = u => u === 'COM' ? 'Comunes' : /^U\d+$/.test(u || '') ? 'Unidad ' + u.slice(1) : u ? u : 'Sin unidad asignada';
  const ordenU = u => u === 'COM' ? 900 : /^U\d+$/.test(u || '') ? +u.slice(1) : u ? 800 : 999;
  const unidadesDe = ug => String(ug || '').split(/[,;+ ]+/).map(x => x.trim().toUpperCase()).filter(Boolean);
  /* «U1 + Comunes»; vacía = toda la central. */
  const unidadesTxt = ug => { const us = unidadesDe(ug); return us.length ? us.sort((a, b) => ordenU(a) - ordenU(b)).map(u => u === 'COM' ? 'Comunes' : u).join(' + ') : 'Toda la central'; };
  const ESTADO_TAG = { pendiente: ['info', 'Pendiente'], por_aprobar: ['recibida', 'Por aprobar'], aprobada: ['aprobada', 'Aprobada'], rechazada: ['rechazada', 'Rechazada · repetir'] };

  async function vista(v, prm, m) {
    const { api, esc, fDia, fFecha, chip } = m;
    const [rondasT, centralesT, sinRondaT] = await Promise.all([api('api/rondas?cerradas=true'), api('api/centrales').catch(() => []),
      api('api/pruebas?ronda_id=0&simuladas=true&limite=2000').catch(() => [])]);
    const verSim = p => !p.simulada || m.verSimuladas;
    const sinRonda = sinRondaT.filter(verSim);
    const anioP = p => String(new Date(p.inicio).getFullYear());
    const todasC = [...new Set([...centralesT.map(c => c.central), ...rondasT.map(r => r.central), ...sinRonda.map(p => p.central)].filter(Boolean))].sort();
    const central = todasC.includes(prm.central) ? prm.central : '';
    const er = prm.er || '';
    const rondas = rondasT.filter(r => (!central || r.central === central) && (!er || r.estado === er))
      .sort((a, b) => b.inicio.localeCompare(a.inicio) || a.central.localeCompare(b.central));
    const centrales = central ? [central] : todasC.filter(c => rondas.some(r => r.central === c) || (!er && sinRonda.some(p => p.central === c)));

    // Qué está abierto. Año: «CENTRAL|AAAA» (por defecto, el más reciente de cada central). Ronda: su id; fuera de ronda: «sin|CENTRAL|AAAA».
    const aniosDe = c => [...new Set([...rondas.filter(r => r.central === c).map(r => r.inicio.slice(0, 4)), ...(er ? [] : sinRonda.filter(p => p.central === c).map(anioP))])].sort().reverse();
    const aniosAb = new Set(prm.anios !== undefined ? prm.anios.split(',').filter(Boolean) : centrales.map(c => aniosDe(c)[0] && `${c}|${aniosDe(c)[0]}`).filter(Boolean));
    const abiertas = new Set((prm.abiertas || '').split(',').filter(Boolean));
    if (prm.ronda_id) { const r = rondasT.find(x => String(x.id) === prm.ronda_id); if (r) { aniosAb.add(`${r.central}|${r.inicio.slice(0, 4)}`); abiertas.add(String(r.id)); } }

    const pct = (a, t) => t ? Math.round(100 * a / t) : 0;
    const barra = (aprob, hechas, total) => `<div class="fila hr-avance" title="${hechas} de ${total} con prueba · ${aprob} aprobadas"><div class="barra-avance" style="flex:1">
        <i style="width:${pct(aprob, total)}%"></i><i class="realizada" style="width:${pct(Math.max(0, hechas - aprob), total)}%"></i></div><span class="sub">${aprob}/${total}</span></div>`;
    const plural = (n, s, p) => `${n} ${n === 1 ? s : (p || s + 's')}`;
    const col = 7;
    const filaRonda = (r, clave) => `<tr class="clic grupo" data-grupo="${r.id}" data-anio="${esc(clave)}" ${aniosAb.has(clave) ? '' : 'hidden'}>
        <td style="padding-left:22px"><span class="flecha-grupo">${abiertas.has(String(r.id)) ? '▾' : '▸'}</span></td>
        <td><b>${esc(r.nombre)}</b><div class="sub">${r.tipo === 'puntual' ? `Puntual · ${plural((r.tags || []).length, 'tag')}` : 'Completa'}</div></td>
        <td><span class="chip hr-unid">${esc(unidadesTxt(r.unidad_gen))}</span></td>
        <td>${fDia(r.inicio)} – ${fDia(r.fin)}</td><td>${m.chipRonda(r)}</td>
        <td style="min-width:170px">${barra(r.tags_aprobados || 0, Math.max(r.tags_aprobados || 0, r.tags_probados || 0), r.tags_total || 0)}${r.n_por_aprobar ? `<div class="sub">${chip('recibida', plural(r.n_por_aprobar, 'prueba') + ' por aprobar')}</div>` : ''}</td>
        <td class="hr-acc">${m.accionesRonda(r)}</td></tr>
      <tr class="detalle-grupo" data-detalle="${r.id}" data-anio="${esc(clave)}" ${aniosAb.has(clave) && abiertas.has(String(r.id)) ? '' : 'hidden'}><td colspan="${col}"><div class="vacio">Cargando…</div></td></tr>`;
    const filaSin = (c, a, ps, clave) => { const k = `sin|${c}|${a}`; return `<tr class="clic grupo" data-grupo="${esc(k)}" data-anio="${esc(clave)}" ${aniosAb.has(clave) ? '' : 'hidden'}>
        <td style="padding-left:22px"><span class="flecha-grupo">${abiertas.has(k) ? '▾' : '▸'}</span></td>
        <td><b>Fuera de ronda</b><div class="sub">Pruebas de ${a} sin ronda (fuera de fecha o libres)</div></td><td></td><td></td><td></td>
        <td><span class="sub">${plural(ps.length, 'prueba')}</span>${ps.filter(m.porAprobar).length ? ` ${chip('recibida', ps.filter(m.porAprobar).length + ' por aprobar')}` : ''}</td><td></td></tr>
      <tr class="detalle-grupo" data-detalle="${esc(k)}" data-anio="${esc(clave)}" ${aniosAb.has(clave) && abiertas.has(k) ? '' : 'hidden'}><td colspan="${col}"><div class="vacio">Cargando…</div></td></tr>`; };
    const bloqueAnio = (c, a) => {
      const clave = `${c}|${a}`, rs = rondas.filter(r => r.central === c && r.inicio.startsWith(a)), sr = er ? [] : sinRonda.filter(p => p.central === c && anioP(p) === a);
      const tot = rs.reduce((s, r) => s + (r.tags_total || 0), 0), apr = rs.reduce((s, r) => s + (r.tags_aprobados || 0), 0);
      return `<tr class="clic anio" data-anio-grupo="${esc(clave)}"><td><span class="flecha-grupo">${aniosAb.has(clave) ? '▾' : '▸'}</span></td>
          <td colspan="${col - 1}"><b style="font-size:14.5px">${a}</b> <span class="sub">· ${plural(rs.length, 'ronda')}${tot ? ` · ${apr} de ${tot} verificaciones aprobadas` : ''}${sr.length ? ` · ${plural(sr.length, 'prueba')} fuera de ronda` : ''}</span></td></tr>
        ${rs.map(r => filaRonda(r, clave)).join('')}${sr.length ? filaSin(c, a, sr, clave) : ''}`;
    };
    const resumenC = c => {
      const rs = rondas.filter(r => r.central === c), ab = rs.find(r => r.estado !== 'cerrada');
      return `${plural(rs.length, 'ronda')}${ab ? ` · abierta: <b>${esc(ab.nombre)}</b> ${m.chipRonda(ab)}` : rs[0] ? ` · última: ${esc(rs[0].nombre)} (${fDia(rs[0].fin)})` : ''}`;
    };
    const EST = { programada: 'Programada', en_curso: 'En curso', atrasada: 'Atrasada', cerrada: 'Cerrada' };
    v.innerHTML = `<div class="cabecera"><h2>Rondas</h2><span class="sub">Historial de ${esc(m.magnitud)} por central, año, ronda y unidad</span></div>
      <form class="filtros tarjeta hr-filtros" id="fHR" onsubmit="event.preventDefault()">
        <div class="hr-centrales" role="group" aria-label="Central">${['', ...todasC].map(c => `<button type="button" data-central="${esc(c)}" class="${c === central ? 'activo' : ''}">${c ? esc(c) : 'Todas'}</button>`).join('')}</div>
        <label>Estado<select name="er"><option value="">Todos</option>${Object.entries(EST).map(([k, t]) => `<option value="${k}" ${k === er ? 'selected' : ''}>${t}</option>`).join('')}</select></label>
        <span class="sub" style="margin-left:auto">Clic en un año para ver sus rondas y en una ronda para ver sus sensores por unidad.</span></form>
      ${centrales.map(c => `<section class="tarjeta hr-central"><div class="cabecera-tarjeta"><h3>${esc(c)}</h3><span class="sub">${resumenC(c)}</span></div>
        <div class="tabla-env"><table class="hr-tabla"><thead><tr><th style="width:34px"></th><th>Ronda</th><th>Unidades</th><th>Fechas</th><th>Estado</th><th>Avance (aprobadas)</th><th></th></tr></thead>
        <tbody>${aniosDe(c).map(a => bloqueAnio(c, a)).join('')}</tbody></table></div></section>`).join('')
        || `<div class="tarjeta vacio">No hay rondas${central ? ' de ' + esc(central) : ''}${er ? ' con ese estado' : ''}. Las rondas se programan en el Calendario de rondas de TRAZA.</div>`}`;

    const recordar = () => {
      const q = new URLSearchParams(Object.entries({ central, er, anios: [...aniosAb].join(','), abiertas: [...abiertas].join(',') }).filter(([k, x]) => x || k === 'anios'));
      history.replaceState(null, '', '#/' + m.ruta + '?' + q); m.alRecordar?.();
    };
    const ir = (c, e) => { const q = new URLSearchParams(Object.entries({ central: c, er: e }).filter(([, x]) => x)); location.hash = '#/' + m.ruta + (q.size ? '?' + q : ''); };
    v.querySelectorAll('[data-central]').forEach(b => b.onclick = () => ir(b.dataset.central, er));
    v.querySelector('#fHR select[name=er]').onchange = e => ir(central, e.target.value);

    // Detalle de una ronda: sus tags agrupados por unidad, cada uno con su prueba más reciente en la ronda.
    const quitable = t => m.admin && !t.n_pruebas && t.estado_ronda === 'pendiente';
    const tablaTags = ts => `<table class="hr-tags"><thead><tr><th>Tag</th><th>Sensor</th><th>Prueba en la ronda</th><th>Resultado</th><th>Estado</th>${m.admin ? '<th></th>' : ''}</tr></thead><tbody>
      ${ts.map(t => `<tr class="clic" data-ir="${t.prueba_ronda ? '#/prueba/' + esc(t.prueba_ronda) : '#/tag/' + encodeURIComponent(t.tid)}">
        <td><span class="mono"><b>${esc(t.tag)}</b></span>${t.agregado ? ' <span class="chip info" title="Agregado a mano a esta ronda">agregado</span>' : ''}<div class="sub">${esc(t.descripcion || t.tid)}</div></td>
        <td>${t.sensor_id ? esc([t.sensor_marca, t.sensor_modelo].filter(Boolean).join(' ') || 'Sensor') + (t.sensor_serie ? `<div class="sub mono">S/N ${esc(t.sensor_serie)}</div>` : '') : '<span class="sub">sin sensor</span>'}</td>
        <td>${t.fecha_ronda ? fFecha(t.fecha_ronda) : '<span class="sub">—</span>'}${t.n_pruebas > 1 ? `<div class="sub">${t.n_pruebas} pruebas en la ronda</div>` : ''}</td>
        <td>${m.chipRes(t.resultado_ronda)}</td><td>${chip(...(ESTADO_TAG[t.estado_ronda] || ['info', t.estado_ronda]))}</td>
        ${m.admin ? `<td class="hr-acc">${quitable(t) ? `<button type="button" class="sec" data-quitar="${esc(t.tid)}" data-nombre="${esc(t.tag)}" title="Quitar este tag de la ronda (se hará en otra ronda)">Quitar</button>` : ''}</td>` : ''}</tr>`).join('')}</tbody></table>`;
    function detalleRonda(d) {
      const r = d.ronda, enRonda = new Set(d.tags.map(t => t.tid));
      const nPor = {}; for (const p of d.pruebas) if (p.tid && verSim(p)) nPor[p.tid] = (nPor[p.tid] || 0) + 1;
      d.tags.forEach(t => t.n_pruebas = nPor[t.tid] || 0);
      const grupos = {}; for (const t of d.tags) (grupos[t.unidad_gen || ''] ||= []).push(t);
      const claves = Object.keys(grupos).sort((a, b) => ordenU(a || null) - ordenU(b || null));
      const otras = d.pruebas.filter(p => verSim(p) && (!p.tid || !enRonda.has(p.tid)));
      const bloques = claves.map(u => {
        const ts = grupos[u], a = ts.filter(t => t.estado_ronda === 'aprobada').length, pa = ts.filter(t => t.estado_ronda === 'por_aprobar').length,
          re = ts.filter(t => t.estado_ronda === 'rechazada').length, pe = ts.filter(t => t.estado_ronda === 'pendiente').length;
        return `<div class="hr-unidad"><div class="hr-unidad-cab"><b>${esc(NOMBRE_U(u || null))}</b>
            <span class="sub">${plural(ts.length, 'sensor', 'sensores')} · ${a} aprobados${pa ? ` · ${pa} por aprobar` : ''}${re ? ` · ${re} rechazados` : ''}${pe ? ` · ${pe} pendientes` : ''}</span>
            <span style="flex:1"></span>${barra(a, ts.length - pe, ts.length)}</div>${tablaTags(ts)}</div>`;
      }).join('');
      // Administradores: agregar un tag de la central que no está en la ronda; los quitados a mano se pueden volver a agregar.
      const quitados = (d.candidatos || []).filter(t => (r.excluidos || []).includes(t.tid));
      const gestion = m.admin && d.candidatos ? `<div class="hr-unidad hr-gestion"><div class="hr-unidad-cab" style="flex-wrap:wrap;gap:8px">
          <b>Tags de la ronda</b>
          <select data-agregar-sel style="min-width:260px;max-width:420px"><option value="">Agregar un tag de ${esc(r.central)}…</option>
            ${d.candidatos.map(t => `<option value="${esc(t.tid)}">${esc(t.tag)}${t.unidad_gen ? ' · ' + esc(t.unidad_gen) : ''}${(r.excluidos || []).includes(t.tid) ? ' (quitado)' : ''}${t.descripcion ? ' — ' + esc(String(t.descripcion).slice(0, 60)) : ''}</option>`).join('')}</select>
          <button type="button" data-agregar>Agregar</button>
          <span class="sub">Vale para temperatura y presión. Para quitar un tag sin pruebas en la ronda, use «Quitar» en su fila.</span></div>
          ${quitados.length ? `<div class="sub" style="margin-top:6px">Quitados de esta ronda: ${quitados.map(t => `<span class="mono">${esc(t.tag)}</span> <button type="button" class="sec mini" data-reagregar="${esc(t.tid)}">Volver a agregar</button>`).join(' · ')}</div>` : ''}
        </div>` : '';
      return `<div class="hr-detalle">
        ${gestion}
        ${bloques || `<div class="vacio">La ronda no abarca sensores de ${esc(m.magnitud)}${r.unidad_gen ? ' en ' + esc(unidadesTxt(r.unidad_gen)) : ''}.</div>`}
        ${otras.length ? `<div class="hr-unidad"><div class="hr-unidad-cab"><b>Otras pruebas de la ronda</b><span class="sub">tags fuera del alcance de la ronda o pruebas libres</span></div>${m.tablaPruebas(otras)}</div>` : ''}
        ${d.pruebas.length > d.tags.filter(t => t.n_pruebas).length ? `<details class="hr-todas"><summary>Todas las pruebas de la ronda (${d.pruebas.length}), también las repetidas</summary>${m.tablaPruebas(d.pruebas)}</details>` : ''}
      </div>`;
    }
    const cargadas = new Set();
    async function abrir(k) {
      const td = v.querySelector(`[data-detalle="${CSS.escape(k)}"] > td`);
      if (!td || cargadas.has(k)) return; cargadas.add(k);
      try {
        if (k.startsWith('sin|')) { const [, c, a] = k.split('|'); td.innerHTML = m.tablaPruebas(sinRonda.filter(p => p.central === c && anioP(p) === a)); }
        else {
          const [d, cand] = await Promise.all([api('api/rondas/' + k), m.admin ? api('api/rondas/' + k + '/candidatos').catch(() => null) : null]);
          d.candidatos = cand; td.innerHTML = detalleRonda(d);
          // Agregar / quitar: se guarda y se vuelve a pintar el detalle (el avance de la fila de la ronda se ve al recargar la pestaña).
          const poner = async (tid, accion, nombre, boton) => {
            if (!tid) return;
            if (boton) boton.disabled = true;
            try {
              await api('api/rondas/' + k + '/tags', { json: { tid, accion } });
              m.toast?.(`${nombre || tid} ${accion === 'agregar' ? 'agregado a' : 'quitado de'} la ronda.`);
              cargadas.delete(k); await abrir(k);
            } catch (e) { m.toast?.(e.message, true); if (boton) boton.disabled = false; }
          };
          td.querySelectorAll('[data-quitar]').forEach(b => b.onclick = ev => { ev.stopPropagation(); poner(b.dataset.quitar, 'quitar', b.dataset.nombre, b); });
          td.querySelectorAll('[data-reagregar]').forEach(b => b.onclick = ev => { ev.stopPropagation(); poner(b.dataset.reagregar, 'agregar', null, b); });
          const sel = td.querySelector('[data-agregar-sel]');
          td.querySelector('[data-agregar]')?.addEventListener('click', ev => { ev.stopPropagation(); poner(sel.value, 'agregar', sel.selectedOptions[0]?.text.split(' ')[0], ev.currentTarget); });
          sel?.addEventListener('click', ev => ev.stopPropagation());
        }
        td.querySelectorAll('tr[data-ir]').forEach(tr => tr.onclick = ev => { if (ev.target.closest('button')) return; ev.stopPropagation(); m.alAbrirFila?.(tr); location.hash = tr.dataset.ir; });
        m.alPintarDetalle?.(td);
      } catch (e) { td.innerHTML = `<div class="aviso err">${esc(e.message)}</div>`; cargadas.delete(k); }
    }
    v.querySelectorAll('tr.anio').forEach(tr => tr.onclick = () => {
      const a = tr.dataset.anioGrupo, si = !aniosAb.has(a);
      if (si) aniosAb.add(a); else aniosAb.delete(a);
      tr.querySelector('.flecha-grupo').textContent = si ? '▾' : '▸';
      tr.closest('tbody').querySelectorAll('tr[data-anio]').forEach(x => { if (x.dataset.anio === a) x.hidden = !si || (x.classList.contains('detalle-grupo') && !abiertas.has(x.dataset.detalle)); });
      if (si) [...abiertas].forEach(abrir);
      recordar();
    });
    v.querySelectorAll('tr.grupo').forEach(tr => tr.onclick = ev => {
      if (ev.target.closest('a, button')) return;
      const k = tr.dataset.grupo, d = v.querySelector(`[data-detalle="${CSS.escape(k)}"]`);
      d.hidden = !d.hidden; tr.querySelector('.flecha-grupo').textContent = d.hidden ? '▸' : '▾';
      if (d.hidden) abiertas.delete(k); else { abiertas.add(k); abrir(k); }
      recordar();
    });
    [...abiertas].filter(k => v.querySelector(`[data-detalle="${CSS.escape(k)}"]`) && !v.querySelector(`[data-detalle="${CSS.escape(k)}"]`).hidden).forEach(abrir);
    if (prm.ronda_id) v.querySelector(`[data-grupo="${CSS.escape(prm.ronda_id)}"]`)?.scrollIntoView({ block: 'center' });
  }

  window.HistorialRondas = { vista, unidadesTxt, unidadesDe, NOMBRE_U };
})();
