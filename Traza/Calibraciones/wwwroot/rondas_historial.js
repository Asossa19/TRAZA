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
        || `<div class="tarjeta vacio">No hay rondas${central ? ' de ' + esc(central) : ''}${er ? ' con ese estado' : ''}. Las rondas se programan en TRAZA › Metrología.</div>`}`;

    const recordar = () => {
      const q = new URLSearchParams(Object.entries({ central, er, anios: [...aniosAb].join(','), abiertas: [...abiertas].join(',') }).filter(([k, x]) => x || k === 'anios'));
      history.replaceState(null, '', '#/' + m.ruta + '?' + q); m.alRecordar?.();
    };
    const ir = (c, e) => { const q = new URLSearchParams(Object.entries({ central: c, er: e }).filter(([, x]) => x)); location.hash = '#/' + m.ruta + (q.size ? '?' + q : ''); };
    v.querySelectorAll('[data-central]').forEach(b => b.onclick = () => ir(b.dataset.central, er));
    v.querySelector('#fHR select[name=er]').onchange = e => ir(central, e.target.value);

    // Detalle de una ronda: sus tags agrupados por unidad, cada uno con su prueba más reciente en la ronda.
    let editable = false;   // 16-12-2026: agregar y quitar tags solo en rondas no cerradas
    const quitable = t => editable && !t.n_pruebas && t.estado_ronda === 'pendiente';
    const tablaTags = ts => `<table class="hr-tags"><thead><tr><th>Tag</th><th>Sensor</th><th>Prueba en la ronda</th><th>Resultado</th><th>Estado</th>${m.admin ? '<th></th>' : ''}</tr></thead><tbody>
      ${ts.map(t => `<tr class="clic" data-ir="${t.prueba_ronda ? '#/prueba/' + esc(t.prueba_ronda) : '#/tag/' + encodeURIComponent(t.tid)}">
        <td><span class="mono"><b>${esc(t.tag)}</b></span>${t.agregado ? ' <span class="chip info" title="Agregado a mano a esta ronda">agregado</span>' : ''}<div class="sub">${esc(t.descripcion || t.tid)}</div></td>
        <td>${t.con_sensor ? esc([t.sensor_marca, t.sensor_modelo].filter(Boolean).join(' ') || 'Sensor') + (t.sensor_serie ? `<div class="sub mono">S/N ${esc(t.sensor_serie)}</div>` : '') : '<span class="sub">sin sensor</span>'}</td>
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
      // Administradores: agregar un tag de la central que no está en la ronda; los quitados a mano se vuelven a agregar desde la ventana «Agregar tags…».
      const gestion = editable && d.candidatos ? `<div class="hr-unidad hr-gestion"><div class="hr-unidad-cab" style="flex-wrap:wrap;gap:8px">
          <b>Tags de la ronda</b>
          <button type="button" class="primario" data-agregar>Agregar tags…</button>
          <span class="sub">Elija uno o varios tags de ${esc(r.central)} que no están en la ronda. Para quitar un tag sin pruebas en la ronda, use «Quitar» en su fila.</span></div>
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
          editable = !!m.admin && d.ronda?.estado !== 'cerrada';
          d.candidatos = editable ? cand : null; td.innerHTML = detalleRonda(d);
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
          td.querySelector('[data-agregar]')?.addEventListener('click', ev => { ev.stopPropagation(); selectorTags(d.ronda, k, m, async () => { cargadas.delete(k); await abrir(k); }); });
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


  /* Selector de tags para una ronda (16-12-2026): ventana con los tags de la central que no están en la ronda, solo de la
     herramienta abierta (temperatura en /ct, presión en /cp), con filtro por unidad, búsqueda y casillas para agregar uno o varios a la vez.
     Cada tag se agrega con la API de su herramienta; todo queda en el calendario central de TRAZA. */
  const MAGS = [['ct', 'Temperatura'], ['cp', 'Presión']];
  async function selectorTags(r, id, m, alListo) {
    if (!document.getElementById('st-estilo')) document.head.insertAdjacentHTML('beforeend', `<style id="st-estilo">
      .st-dlg { width: min(1040px, 95vw); max-height: 88vh; overflow: hidden; padding: 0; border: 1px solid var(--linea-f); border-radius: 10px; background: var(--panel); color: var(--tinta); }
      .st-dlg::backdrop { background: rgba(0,0,0,.55); }
      .st-cuerpo { display: flex; flex-direction: column; max-height: 88vh; }
      .st-cab, .st-pie { padding: 14px 18px; display: flex; flex-wrap: wrap; gap: 10px; align-items: center; }
      .st-cab { border-bottom: 1px solid var(--linea); flex-wrap: nowrap; } .st-cab > * { flex-shrink: 0; } .st-pie { border-top: 1px solid var(--linea); }
      .st-cab h3 { margin: 0 12px 0 0; font-size: 16px; }
      .st-seg { display: inline-flex; border: 1px solid var(--linea-f); border-radius: 8px; overflow: hidden; }
      .st-seg button { border: 0; border-radius: 0; background: transparent; padding: 6px 14px; }
      .st-seg button.activo { background: var(--acento-suave, rgba(45,190,170,.18)); color: var(--acento, #2dbeaa); font-weight: 600; }
      .st-lista { overflow: auto; flex: 1 1 auto; min-height: 240px; }
      .st-lista table { width: 100%; } .st-lista td, .st-lista th { padding: 7px 12px; }
      .st-lista tbody tr { cursor: pointer; } .st-lista tbody tr:hover td { background: var(--panel-2); }
      .st-lista tr.sel td { background: var(--acento-suave, rgba(45,190,170,.12)); }
      .st-lista thead th { position: sticky; top: 0; background: var(--panel); z-index: 1; }
    </style>`);
    const dlg = document.createElement('dialog'); dlg.className = 'st-dlg';
    let mag = (m.magnitud || '').startsWith('pres') ? 'cp' : 'ct', unidad = '', q = '', listas = {}, elegidos = new Set();
    dlg.innerHTML = `<div class="st-cuerpo">
      <div class="st-cab"><h3>Agregar tags de ${MAGS.find(x => x[0] === mag)[1].toLowerCase()} a ${esc(r.nombre)}</h3>
        <span class="sub" title="Una ronda es de una sola central">Central <b>${esc(r.central)}</b></span>
        <select data-unidad aria-label="Unidad"></select>
        <input data-q placeholder="Buscar tag o descripción" style="flex:1 1 120px;min-width:100px;flex-shrink:1">
        <button type="button" class="sec" data-cerrar title="Cerrar (Esc)">✕</button></div>
      <div class="st-lista" data-lista><div class="vacio">Cargando…</div></div>
      <div class="st-pie"><label style="display:flex;gap:6px;align-items:center"><input type="checkbox" data-todos> Marcar todos los visibles</label>
        <span class="sub" data-cuenta></span><span style="flex:1"></span>
        <button type="button" class="sec" data-cancelar>Cancelar</button><button type="button" class="primario" data-ok disabled>Agregar</button></div></div>`;
    document.body.append(dlg); dlg.showModal();
    const $d = s => dlg.querySelector(s), clave = (k, tid) => k + '|' + tid;
    const cerrar = () => { dlg.close(); dlg.remove(); };
    dlg.addEventListener('close', () => dlg.remove());
    $d('[data-cerrar]').onclick = $d('[data-cancelar]').onclick = cerrar;
    async function cargar(k) {
      if (listas[k]) return listas[k];
      const res = await fetch(`/${k}/api/rondas/${id}/candidatos`, { credentials: 'same-origin', cache: 'no-store' });
      const j = await res.json().catch(() => null); if (!res.ok) throw new Error(j?.error || `Error ${res.status}`);
      return listas[k] = j || [];
    }
    function cuenta() {
      const n = elegidos.size, porMag = MAGS.map(([k, nom]) => [nom, [...elegidos].filter(x => x.startsWith(k + '|')).length]).filter(x => x[1]);
      $d('[data-cuenta]').textContent = n ? `${n} elegido${n === 1 ? '' : 's'}${porMag.length > 1 ? ' (' + porMag.map(([a, b]) => `${b} de ${a.toLowerCase()}`).join(', ') + ')' : ''}` : 'Ninguno elegido';
      $d('[data-ok]').disabled = !n; $d('[data-ok]').textContent = n ? `Agregar ${n}` : 'Agregar';
    }
    async function pintar() {
      dlg.querySelectorAll('[data-mag]').forEach(b => b.classList.toggle('activo', b.dataset.mag === mag));
      let lista;
      try { lista = await cargar(mag); } catch (e) { $d('[data-lista]').innerHTML = `<div class="aviso err">${esc(e.message)}</div>`; return; }
      const us = [...new Set(lista.map(t => t.unidad_gen || ''))].sort((a, b) => ordenU(a) - ordenU(b));
      if (!us.includes(unidad)) unidad = '';
      $d('[data-unidad]').innerHTML = `<option value="">Todas las unidades</option>` + us.map(u => `<option value="${esc(u)}" ${u === unidad ? 'selected' : ''}>${esc(NOMBRE_U(u || null))}</option>`).join('');
      const qq = q.toLowerCase(), vis = lista.filter(t => (!unidad || (t.unidad_gen || '') === unidad) && (!qq || `${t.tag} ${t.descripcion || ''}`.toLowerCase().includes(qq)));
      $d('[data-lista]').innerHTML = !lista.length ? `<div class="vacio">Todos los tags de ${MAGS.find(x => x[0] === mag)[1].toLowerCase()} de ${esc(r.central)} ya están en la ronda.</div>`
        : !vis.length ? '<div class="vacio">Ningún tag con ese filtro.</div>'
        : `<table><thead><tr><th style="width:36px"></th><th>Tag</th><th style="width:130px">Unidad</th><th>Descripción</th></tr></thead><tbody>
          ${vis.map(t => { const c = clave(mag, t.tid), on = elegidos.has(c), quitado = (r.excluidos || []).includes(t.tid);
            return `<tr data-c="${esc(c)}" class="${on ? 'sel' : ''}"><td><input type="checkbox" ${on ? 'checked' : ''} aria-label="Elegir ${esc(t.tag)}"></td>
              <td><b class="mono">${esc(t.tag)}</b>${quitado ? ' <span class="sub">(quitado de esta ronda)</span>' : ''}</td><td>${esc(NOMBRE_U(t.unidad_gen || null))}</td><td class="sub">${esc(t.descripcion || '')}</td></tr>`; }).join('')}</tbody></table>`;
      dlg.querySelectorAll('tr[data-c]').forEach(tr => tr.onclick = () => {
        const c = tr.dataset.c, on = !elegidos.has(c); on ? elegidos.add(c) : elegidos.delete(c);
        tr.classList.toggle('sel', on); tr.querySelector('input').checked = on; cuenta(); marcarTodos();
      });
      marcarTodos(); cuenta();
    }
    const visibles = () => [...dlg.querySelectorAll('tr[data-c]')].map(tr => tr.dataset.c);
    function marcarTodos() { const v = visibles(), cb = $d('[data-todos]'); cb.checked = v.length > 0 && v.every(c => elegidos.has(c)); cb.disabled = !v.length; }
    $d('[data-todos]').onchange = e => { visibles().forEach(c => e.target.checked ? elegidos.add(c) : elegidos.delete(c)); pintar(); };
    
    $d('[data-unidad]').onchange = e => { unidad = e.target.value; pintar(); };
    $d('[data-q]').oninput = e => { q = e.target.value.trim(); pintar(); };
    $d('[data-ok]').onclick = async ev => {
      const b = ev.currentTarget; b.disabled = true; let ok = 0; const errores = [];
      for (const c of elegidos) {
        const [k, tid] = c.split('|'); b.textContent = `Agregando ${ok + errores.length + 1} de ${elegidos.size}…`;
        try {
          const res = await fetch(`/${k}/api/rondas/${id}/tags`, { method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ tid, accion: 'agregar' }) });
          if (!res.ok) { const j = await res.json().catch(() => null); throw new Error(j?.error || `Error ${res.status}`); }
          ok++;
        } catch (e) { errores.push(`${(listas[k] || []).find(t => t.tid === tid)?.tag || tid}: ${e.message}`); }
      }
      cerrar();
      if (ok) m.toast?.(`${ok} tag${ok === 1 ? '' : 's'} agregado${ok === 1 ? '' : 's'} a la ronda.`);
      if (errores.length) m.toast?.(errores.join(' · '), true);
      await alListo?.();
    };
    pintar();
  }
  window.HistorialRondas = { vista, unidadesTxt, unidadesDe, NOMBRE_U };
})();
