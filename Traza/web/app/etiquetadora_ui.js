/* TRAZA · Etiquetadora · interfaz COMPARTIDA por TRAZA (vistas/etiquetadora.js) y la Estación (se enlaza en su wwwroot).
   Diseñador libre y plantillas personales: etiquetadora_disenador.js (fase 3).
   Fase 2 (16-12-2026): uno o varios tags (filtros o ronda), vista previa de cada etiqueta, impresión en un solo trabajo e historial
   con reimpresión. Cada lado pasa sus rutas y sus clases:
     EtiquetadoraUI.montar(cont, { api, rondas, rondaTags(id, mag), avisar(msg, error), puedeImprimir, cls: { tarjeta, sub, primario, aviso, avisoMal } }) */
(function () {
  const esc = v => String(v ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const CAMPOS = { tag: 'Nombre del tag', tid: 'TG-', descripcion: 'Descripción', central: 'Central', unidad: 'Unidad', magnitud: 'Magnitud', sensor: 'Sensor', serie: 'Serie', fecha_verificacion: 'Fecha de verificación', vence: 'Vence', resultado: 'Resultado' };
  const EJEMPLO = { tag: 'CENTRAL_U1_EQUIPO_SEÑAL', tid: 'TG-000000', central: 'CENTRAL', unidad: 'U1', descripcion: 'Descripción del tag', magnitud: 'Presión', sensor: 'Marca Modelo', serie: '000000', fecha_verificacion: 'dd/mm/aaaa', vence: 'dd/mm/aaaa', resultado: 'Cumple' };
  const MAX = 300;
  const fFecha = iso => iso ? new Date(iso).toLocaleString('es-CR', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: false }) : '—';

  function estilos() {
    if (document.getElementById('etq-estilos')) return;
    const s = document.createElement('style'); s.id = 'etq-estilos';
    s.textContent = `
.etq [hidden] { display: none !important; }
.etq-per { font-size: 10.5px; font-weight: 600; color: var(--etq-acento); border: 1px solid currentColor; border-radius: 8px; padding: 0 6px; margin-left: 4px; }
.etq-tz input:not([type=checkbox]), .etq-tz select, .etq-tz textarea { background: var(--panel); color: inherit; border: 1px solid var(--linea-f); border-radius: 8px; padding: 6px 9px; font: inherit; font-size: 13px; }
.etd { display: grid; grid-template-columns: minmax(0, 1fr) 330px; gap: 16px; align-items: start; }
@media (max-width: 1000px) { .etd { grid-template-columns: minmax(0, 1fr); } }
.etd-cab, .etd-borr { display: flex; align-items: center; gap: 14px; margin-bottom: 14px; font-size: 13px; } .etd-cab > :first-child { flex: 1; }
.etd-borr { padding: 10px 14px; border: 1px solid var(--etq-acento); border-radius: 10px; }
.etd-lista { display: grid; grid-template-columns: repeat(auto-fill, minmax(240px, 1fr)); gap: 12px; margin-bottom: 20px; }
.etd-ficha { border: 1px solid var(--etq-linea); border-radius: 10px; padding: 12px; display: flex; flex-direction: column; gap: 6px; font-size: 13px; }
.etd-mini { height: 110px; display: grid; place-items: center; background: var(--etq-suave); border-radius: 8px; } .etd-mini img { max-width: 90%; max-height: 90px; background: #fff; border-radius: 3px; }
.etd-acc { display: flex; flex-wrap: wrap; gap: 4px 14px; margin-top: auto; } .etq-link.etq-err { color: #e5534b; }
.etd-barra { display: flex; flex-wrap: wrap; gap: 6px; align-items: center; margin-bottom: 12px; } .etd-sep { width: 1px; height: 20px; background: var(--etq-linea); margin: 0 4px; }
.etd-b { border: 1px solid var(--etq-linea); background: transparent; color: inherit; border-radius: 8px; padding: 6px 10px; font: inherit; font-size: 12.5px; cursor: pointer; } .etd-b:hover { border-color: var(--etq-acento); } .etd-b:disabled { opacity: .4; cursor: default; }
.etd-mesa { display: grid; place-items: center; min-height: 260px; padding: 24px 0; background: var(--etq-suave); border-radius: 10px; overflow: hidden; }
.etd-lienzo { position: relative; background: #fff; border-radius: 3px; box-shadow: 0 2px 14px rgba(0,0,0,.3); outline: none; touch-action: none; user-select: none; }
.etd-lienzo:focus-visible { box-shadow: 0 0 0 3px color-mix(in srgb, var(--etq-acento) 40%, transparent); }
.etd-lienzo img { position: absolute; inset: 0; width: 100%; height: 100%; max-width: none; pointer-events: none; }
.etd-el { position: absolute; cursor: move; box-sizing: border-box; outline: 1px dashed rgba(30,120,200,.45); } .etd-el::before { content: ''; position: absolute; inset: -4px; } .etd-el:hover { outline-color: #1e78c8; } .etd-el.sel { outline: 2px solid #1e78c8; z-index: 2; }
.etd-tira { position: absolute; right: -7px; bottom: -7px; width: 13px; height: 13px; background: #1e78c8; border: 2px solid #fff; border-radius: 50%; cursor: nwse-resize; box-sizing: border-box; }
.etd-ayuda { font-size: 12px; margin-top: 8px; } .etd-prueba { margin-top: 12px; font-size: 12.5px; } .etd-prueba label { display: flex; flex-direction: column; gap: 3px; }
.etd-props { display: grid; grid-template-columns: 1fr 1fr; gap: 9px 10px; margin-bottom: 18px; font-size: 12.5px; } .etd-props .todo { grid-column: 1 / -1; } .etd-props label { display: flex; flex-direction: column; gap: 3px; min-width: 0; }
.etd-props input:not([type=checkbox]), .etd-props select, .etd-props textarea { width: 100%; box-sizing: border-box; min-width: 0; } .etd-props textarea { resize: vertical; }
.etd-props .etd-chk { flex-direction: row; align-items: center; gap: 7px; } .etd-medidas { display: grid; grid-template-columns: repeat(4, 1fr); gap: 6px; }
.etd-guardar { display: flex; gap: 8px; flex-wrap: wrap; }
.etq { --etq-linea: var(--linea, rgba(127,127,127,.3)); --etq-suave: var(--panel-2, rgba(127,127,127,.1)); --etq-acento: var(--acento, #3cc3b1); }
.etq-pest { display: inline-flex; border: 1px solid var(--etq-linea); border-radius: 10px; overflow: hidden; margin: 0 0 16px; }
.etq-pest button { border: 0; border-right: 1px solid var(--etq-linea); background: transparent; color: inherit; opacity: .75; padding: 8px 16px; font: inherit; font-weight: 600; font-size: 13px; cursor: pointer; }
.etq-pest button:last-child { border-right: 0; } .etq-pest button.activa { opacity: 1; color: var(--etq-acento); background: color-mix(in srgb, var(--etq-acento) 14%, transparent); }
.etq-grid { display: grid; grid-template-columns: minmax(300px, 1fr) minmax(260px, .9fr) minmax(420px, 1.5fr); gap: 16px; align-items: start; }
@media (max-width: 1300px) { .etq-grid { grid-template-columns: 1fr 1fr; } .etq-vista { grid-column: 1 / -1; } }
.etq h3 { margin: 0 0 10px; font-size: 14px; } .etq .etq-c { min-width: 0; margin: 0; }
.etq input[type=search], .etq select.ancho, .etq-campos input { width: 100%; box-sizing: border-box; }
.etq-modo { display: flex; gap: 6px; margin-bottom: 10px; flex-wrap: wrap; }
.etq-modo button { border: 1px solid var(--etq-linea); background: transparent; color: inherit; border-radius: 14px; padding: 4px 12px; font: inherit; font-size: 12.5px; cursor: pointer; }
.etq-modo button.activa { border-color: var(--etq-acento); color: var(--etq-acento); }
.etq-filtros { display: grid; grid-template-columns: 1fr 1fr; gap: 8px; margin-bottom: 8px; } .etq-filtros .todo { grid-column: 1 / -1; }
.etq-filtros label { display: flex; flex-direction: column; gap: 3px; font-size: 12px; }
.etq-lista { display: flex; flex-direction: column; gap: 1px; max-height: 320px; overflow: auto; border: 1px solid var(--etq-linea); border-radius: 8px; margin: 6px 0; }
.etq-lista label, .etq-lista button { display: flex; gap: 8px; align-items: flex-start; text-align: left; background: transparent; border: 0; padding: 6px 8px; color: inherit; cursor: pointer; font: inherit; font-size: 12.5px; }
.etq-lista label:hover, .etq-lista button:hover { background: var(--etq-suave); }
.etq-lista span { display: flex; flex-direction: column; gap: 1px; min-width: 0; }
.etq-sel { margin-top: 10px; border-top: 1px solid var(--etq-linea); padding-top: 10px; }
.etq-sel-cab { display: flex; align-items: center; gap: 8px; margin-bottom: 6px; font-size: 13px; } .etq-sel-cab b { margin-right: auto; }
.etq-chips { display: flex; flex-wrap: wrap; gap: 4px; max-height: 160px; overflow: auto; }
.etq-chip { display: inline-flex; align-items: center; gap: 4px; padding: 2px 4px 2px 8px; border: 1px solid var(--etq-linea); border-radius: 12px; font-size: 11.5px; font-family: ui-monospace, Consolas, monospace; }
.etq-chip button { border: 0; background: transparent; color: inherit; cursor: pointer; opacity: .6; padding: 0 3px; font-size: 13px; } .etq-chip button:hover { opacity: 1; }
.etq-link { border: 0; background: transparent; color: var(--etq-acento); cursor: pointer; font: inherit; font-size: 12.5px; padding: 0; }
.etq-pls { display: flex; flex-direction: column; gap: 8px; }
.etq-pl { display: grid; grid-template-columns: 96px minmax(0, 1fr); column-gap: 10px; text-align: left; background: transparent; border: 1px solid var(--etq-linea); border-radius: 10px; padding: 8px; color: inherit; cursor: pointer; font: inherit; font-size: 12.5px; white-space: normal; width: 100%; }
.etq-pl img { grid-row: 1 / 3; width: 96px; height: 48px; object-fit: contain; background: #fff; border-radius: 4px; border: 1px solid var(--etq-linea); }
.etq-pl.activa { border-color: var(--etq-acento); box-shadow: 0 0 0 2px color-mix(in srgb, var(--etq-acento) 25%, transparent); }
.etq-previa { display: flex; flex-direction: column; align-items: center; gap: 6px; padding: 18px; border-radius: 10px; background: var(--etq-suave); min-height: 120px; justify-content: center; }
.etq-previa img, .etq-mini img { background: #fff; border-radius: 4px; box-shadow: 0 2px 10px rgba(0,0,0,.25); }
.etq-minis { display: grid; grid-template-columns: repeat(auto-fill, minmax(150px, 1fr)); gap: 10px; max-height: 520px; overflow: auto; padding: 4px; }
.etq-mini { display: flex; flex-direction: column; gap: 4px; align-items: center; background: transparent; border: 1px solid transparent; border-radius: 8px; padding: 6px; color: inherit; cursor: pointer; font: inherit; font-size: 11px; }
.etq-mini img { width: 100%; aspect-ratio: 2 / 1; object-fit: contain; } .etq-mini:hover { border-color: var(--etq-linea); }
.etq-mini.activa { border-color: var(--etq-acento); } .etq-mini.aviso-et img { outline: 2px solid #e8a23a; } .etq-mini .nom { max-width: 100%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-family: ui-monospace, Consolas, monospace; }
.etq-campos { display: grid; grid-template-columns: 1fr 1fr; gap: 8px 12px; margin: 12px 0; font-size: 12.5px; } .etq-campos > div { grid-column: 1 / -1; }
.etq-campos label, .etq-imprimir label { display: flex; flex-direction: column; gap: 3px; font-size: 12.5px; }
.etq-imprimir { display: flex; align-items: flex-end; gap: 12px; flex-wrap: wrap; margin-top: 10px; } .etq-imprimir input[type=number] { width: 70px; }
.etq-avisos > * { margin-top: 8px; } .etq-err { color: #e5534b; }
.etq-hist table { width: 100%; border-collapse: collapse; font-size: 12.5px; } .etq-hist th, .etq-hist td { text-align: left; padding: 7px 8px; border-bottom: 1px solid var(--etq-linea); vertical-align: top; }
.etq-hist th { font-weight: 600; opacity: .7; font-size: 12px; } .etq-hist .mono { font-family: ui-monospace, Consolas, monospace; font-size: 11.5px; }
.etq-reimp { display: flex; gap: 8px; align-items: flex-end; flex-wrap: wrap; padding: 8px; background: var(--etq-suave); border-radius: 8px; }
.etq-reimp label { display: flex; flex-direction: column; gap: 3px; font-size: 12px; }`;
    document.head.appendChild(s);
  }

  async function montar(raiz, o) {
    estilos();
    const C = Object.assign({ tarjeta: 'tarjeta', sub: 'tenue', primario: 'boton primario', aviso: 'aviso', avisoMal: 'aviso' }, o.cls || {});
    const A = o.api;
    const st = { pest: 'imprimir', modo: 'uno', sel: [], datos: {}, plantillas: [], plantilla: null, valores: {}, actual: null, imp: { por_defecto: 'M511', impresoras: [] }, filtros: { centrales: [], unidades: [] }, rondas: null };
    let nPrevia = 0; // turno de la vista previa (descarta respuestas viejas)
    const $ = s => raiz.querySelector(s);
    const pedir = async (url, opc = {}) => {
      const r = await fetch(url, { credentials: 'same-origin', cache: 'no-store', ...opc, headers: opc.body ? { 'Content-Type': 'application/json' } : {} });
      if (!r.ok) { let m = `Error ${r.status}`; try { const j = await r.json(); m = j.error || j.message || m; } catch { } throw new Error(m); }
      return r;
    };
    const json = async (u, x) => (await pedir(u, x)).json();
    const post = (u, b) => ({ method: 'POST', body: JSON.stringify(b) });

    raiz.innerHTML = `<div class="etq ${C.sub === 'tenue' ? 'etq-tz' : ''}"><nav class="etq-pest">${o.puedeImprimir ? '<button data-p="imprimir" class="activa">Imprimir</button>' : ''}<button data-p="disenar">Diseñar</button><button data-p="historial">Historial</button></nav><div id="etq-cuerpo"></div></div>`;
    raiz.querySelectorAll('.etq-pest button').forEach(b => b.onclick = () => ir(b.dataset.p));
    try { [st.plantillas, st.imp, st.filtros] = await Promise.all([json(A + '/plantillas'), o.puedeImprimir ? json(A + '/impresoras').catch(() => st.imp) : st.imp, json(A + '/filtros').catch(() => st.filtros)]); }
    catch (e) { $('#etq-cuerpo').innerHTML = `<div class="${C.avisoMal}">${esc(e.message)}</div>`; return; }
    st.plantilla = st.plantillas[0] || null;
    function ir(p) {
      st.pest = p; raiz.querySelectorAll('.etq-pest button').forEach(x => x.classList.toggle('activa', x.dataset.p === p));
      if (p === 'historial') historial(); else if (p === 'disenar') disenar(); else imprimir();
    }
    if (!o.puedeImprimir) return ir('disenar');   // TRAZA: se imprime solo en la Estación (la impresora va en la PC del técnico)
    imprimir();
    if (o.tid) await agregar([o.tid], true);

    /* ================= Imprimir ================= */
    function imprimir() {
      $('#etq-cuerpo').innerHTML = `<div class="etq-grid">
        <section class="${C.tarjeta} etq-c"><h3>1 · Tags</h3>
          <div class="etq-modo"><button data-m="uno">Un tag</button><button data-m="varios">Varios con filtros</button><button data-m="ronda">Tags de una ronda</button></div>
          <div id="etq-elegir"></div>
          <div class="etq-sel"><div class="etq-sel-cab"><b id="etq-n"></b><button class="etq-link" id="etq-limpiar" type="button">Quitar todos</button></div><div class="etq-chips" id="etq-chips"></div></div></section>
        <section class="${C.tarjeta} etq-c"><h3>2 · Plantilla</h3><div class="etq-pls" id="etq-pls"></div></section>
        <section class="${C.tarjeta} etq-c etq-vista"><h3>3 · Vista previa e impresión</h3>
          <div id="etq-previa"></div><div class="etq-avisos" id="etq-avisos"></div><div class="etq-campos" id="etq-campos"></div>
          <div class="etq-imprimir"><label>Impresora <select id="etq-imp"></select></label><label>Copias <input id="etq-copias" type="number" min="1" max="20" value="1"></label>
            <button class="${C.primario}" id="etq-ok" type="button" disabled>Imprimir</button></div>
          <div class="${C.sub}" id="etq-estimp"></div></section></div>`;
      raiz.querySelectorAll('[data-m]').forEach(b => b.onclick = () => { st.modo = b.dataset.m; elegir(); });
      $('#etq-limpiar').onclick = () => { st.sel = []; st.valores = {}; st.actual = null; cambio(); };
      $('#etq-ok').onclick = mandar;
      impresoras($('#etq-imp'), $('#etq-estimp'));
      elegir(); cambio();
    }
    function impresoras(sel, est) {
      const l = st.imp.impresoras || [];
      sel.innerHTML = l.length ? l.map(i => `<option value="${esc(i.nombre)}" ${i.nombre === st.imp.por_defecto ? 'selected' : ''}>${esc(i.nombre)}${i.instalada ? ` · ${i.ancho_mm} × ${i.alto_mm} mm` : ' · no instalada'}</option>`).join('')
        : `<option value="${esc(st.imp.por_defecto)}">${esc(st.imp.por_defecto)}</option>`;
      const pinta = () => { if (!est) return; const i = l.find(x => x.nombre === sel.value);
        est.innerHTML = !i ? 'No se encontró ninguna impresora de etiquetas instalada en esta PC.' : i.mensaje ? `<span class="etq-err">${esc(i.mensaje)}</span>` : `${esc(i.nombre)} lista · cartucho de ${i.ancho_mm} × ${i.alto_mm} mm`; };
      sel.onchange = pinta; pinta();
    }
    const fila = t => `<b class="mono">${esc(t.tag)}</b><span class="${C.sub}">${esc([t.tid, t.central, t.unidad].filter(Boolean).join(' · '))}${t.descripcion ? ' · ' + esc(t.descripcion) : ''}</span>`;
    const opciones = (l, v, todas) => `<option value="">${todas}</option>` + l.map(x => `<option ${x === v ? 'selected' : ''}>${esc(x)}</option>`).join('');

    // Paso 1: cómo se eligen los tags.
    async function elegir() {
      raiz.querySelectorAll('[data-m]').forEach(b => b.classList.toggle('activa', b.dataset.m === st.modo));
      const c = $('#etq-elegir');
      if (st.modo === 'uno') {
        c.innerHTML = `<input id="etq-q" type="search" placeholder="Buscar tag por nombre, TG- o descripción…" autocomplete="off"><div class="etq-lista" id="etq-res" hidden></div>`;
        let h; $('#etq-q').oninput = e => { clearTimeout(h); h = setTimeout(async () => {
          const q = e.target.value.trim(), r = $('#etq-res'); if (q.length < 2) { r.hidden = true; return; }
          const l = await json(A + '/tags?' + new URLSearchParams({ q }));
          r.hidden = false; r.innerHTML = l.length ? l.map(t => `<button type="button" data-tid="${esc(t.tid)}"><span>${fila(t)}</span></button>`).join('') : `<div class="${C.sub}" style="padding:8px">Sin resultados.</div>`;
          r.querySelectorAll('[data-tid]').forEach(b => b.onclick = () => { r.hidden = true; $('#etq-q').value = ''; agregar([b.dataset.tid], true); });
        }, 200); };
        $('#etq-q').focus();
      } else if (st.modo === 'varios') {
        c.innerHTML = `<div class="etq-filtros">
          <label>Central<select id="etq-fc" class="ancho">${opciones(st.filtros.centrales, '', 'Todas')}</select></label>
          <label>Unidad<select id="etq-fu" class="ancho">${opciones(st.filtros.unidades, '', 'Todas')}</select></label>
          <label>Herramienta<select id="etq-fm" class="ancho"><option value="">Todas</option><option value="temperatura">Temperatura</option><option value="presion">Presión</option></select></label>
          <label>Texto<input id="etq-ft" type="search" placeholder="Nombre, TG- o descripción"></label></div>
          <div class="etq-sel-cab"><span class="${C.sub}" id="etq-fn"></span><button class="etq-link" id="etq-todos" type="button">Marcar todos</button></div>
          <div class="etq-lista" id="etq-fl"></div>
          <button class="${C.primario}" id="etq-add" type="button" disabled>Agregar marcados</button>`;
        const buscar = async () => {
          const q = { central: $('#etq-fc').value, unidad: $('#etq-fu').value, magnitud: $('#etq-fm').value, q: $('#etq-ft').value.trim(), limite: 1000 };
          const l = q.central || q.unidad || q.magnitud || q.q.length >= 2 ? await json(A + '/tags?' + new URLSearchParams(q)) : [];
          $('#etq-fn').textContent = l.length ? `${l.length} tag${l.length === 1 ? '' : 's'}${l.length >= 1000 ? ' (los primeros 1000)' : ''}` : 'Elija al menos un filtro.';
          $('#etq-fl').innerHTML = l.map(t => `<label><input type="checkbox" value="${esc(t.tid)}" ${st.sel.includes(t.tid) ? 'checked disabled' : ''}><span>${fila(t)}</span></label>`).join('');
          const act = () => $('#etq-add').disabled = !$('#etq-fl').querySelector('input:checked:not(:disabled)');
          $('#etq-fl').onchange = act; act();
        };
        let h; ['#etq-fc', '#etq-fu', '#etq-fm'].forEach(s => $(s).onchange = buscar); $('#etq-ft').oninput = () => { clearTimeout(h); h = setTimeout(buscar, 250); };
        $('#etq-todos').onclick = () => { $('#etq-fl').querySelectorAll('input:not(:disabled)').forEach(i => i.checked = true); $('#etq-fl').onchange?.(); };
        $('#etq-add').onclick = () => agregar([...$('#etq-fl').querySelectorAll('input:checked:not(:disabled)')].map(i => i.value)).then(buscar);
        buscar();
      } else {
        c.innerHTML = `<div class="${C.sub}">Cargando rondas…</div>`;
        try { st.rondas ??= (await json(o.rondas)).sort((a, b) => String(b.inicio).localeCompare(String(a.inicio))); }
        catch (e) { c.innerHTML = `<div class="${C.avisoMal}">${esc(e.message)}</div>`; return; }
        c.innerHTML = `<div class="etq-filtros"><label class="todo">Ronda<select id="etq-r" class="ancho">${st.rondas.map(r => `<option value="${r.id}">${esc(r.nombre)} · ${esc(r.central)}${r.estado === 'cerrada' ? ' (cerrada)' : ''}</option>`).join('')}</select></label>
          <label>Herramienta<select id="etq-rm" class="ancho"><option value="ambas">Temperatura y presión</option><option value="temperatura">Temperatura</option><option value="presion">Presión</option></select></label>
          <label>Cuáles<select id="etq-ra" class="ancho"><option value="aprobados">Solo con prueba aprobada</option><option value="todos">Todos los tags de la ronda</option></select></label></div>
          <button class="${C.primario}" id="etq-rok" type="button" ${st.rondas.length ? '' : 'disabled'}>Agregar los tags de la ronda</button><div class="${C.sub}" id="etq-rmsg"></div>`;
        $('#etq-rok').onclick = async () => {
          const id = $('#etq-r').value, m = $('#etq-rm').value, solo = $('#etq-ra').value === 'aprobados';
          const mags = m === 'ambas' ? ['temperatura', 'presion'] : [m];
          try {
            const ls = await Promise.all(mags.map(x => json(o.rondaTags(id, x)).then(d => d.tags || []).catch(() => [])));
            const tids = ls.flat().filter(t => !solo || t.estado_ronda === 'aprobada').map(t => t.tid);
            $('#etq-rmsg').textContent = tids.length ? '' : solo ? 'La ronda no tiene tags con prueba aprobada.' : 'La ronda no tiene tags.';
            if (tids.length) await agregar(tids);
          } catch (e) { $('#etq-rmsg').textContent = e.message; }
        };
      }
    }

    async function agregar(tids, reemplazar) {
      const nuevos = [...new Set(tids)].filter(t => reemplazar || !st.sel.includes(t));
      if (reemplazar) { st.sel = []; st.valores = {}; }
      if (st.sel.length + nuevos.length > MAX) { o.avisar(`Como máximo ${MAX} etiquetas por trabajo: se agregaron las primeras.`, true); nuevos.length = Math.max(0, MAX - st.sel.length); }
      st.sel.push(...nuevos);
      await Promise.all(nuevos.filter(t => !st.datos[t]).map(t => json(A + '/datos/' + encodeURIComponent(t)).then(d => st.datos[t] = d).catch(() => st.datos[t] = { tid: t, tag: t })));
      if (st.sel.length === 1) st.actual = st.sel[0];
      cambio();
    }

    function cambio() {
      const n = st.sel.length;
      $('#etq-n').textContent = n ? `${n} etiqueta${n === 1 ? '' : 's'} para imprimir` : 'Todavía no hay tags elegidos';
      $('#etq-limpiar').hidden = !n;
      $('#etq-chips').innerHTML = st.sel.map(t => `<span class="etq-chip" title="${esc(st.datos[t]?.descripcion || '')}">${esc(st.datos[t]?.tag || t)}<button type="button" data-q="${esc(t)}" title="Quitar">×</button></span>`).join('');
      $('#etq-chips').querySelectorAll('[data-q]').forEach(b => b.onclick = () => { st.sel = st.sel.filter(x => x !== b.dataset.q); delete st.valores[b.dataset.q]; if (st.actual === b.dataset.q) st.actual = st.sel[0] || null; cambio(); });
      if (n === 1) st.actual = st.sel[0];
      $('#etq-ok').textContent = n > 1 ? `Imprimir ${n} etiquetas` : 'Imprimir';
      plantillas(); previa();
    }

    // Paso 2: plantillas con miniatura (con el primer tag elegido o con un ejemplo).
    function plantillas() {
      const c = $('#etq-pls'), t = st.sel[0];
      c.innerHTML = st.plantillas.map(p => `<button type="button" class="etq-pl ${p.id === st.plantilla?.id ? 'activa' : ''}" data-id="${p.id}"><img alt="" data-mini="${p.id}">
        <b>${esc(p.nombre)}${p.oficial ? '' : ' <span class="etq-per">Mía</span>'}</b><span class="${C.sub}">${esc(p.descripcion || '')} · ${p.ancho_mm} × ${p.alto_mm} mm</span></button>`).join('') || `<div class="${C.sub}">No hay plantillas.</div>`;
      c.querySelectorAll('[data-id]').forEach(b => b.onclick = () => { st.plantilla = st.plantillas.find(p => p.id === +b.dataset.id); plantillas(); previa(); });
      st.plantillas.forEach(async p => {
        const img = c.querySelector(`[data-mini="${p.id}"]`); if (!img) return;
        try { img.src = URL.createObjectURL(await (await pedir(A + '/vista', post(0, { plantilla_id: p.id, tid: t || null, valores: t ? st.valores[t] || null : EJEMPLO }))).blob()); } catch { }
      });
    }

    // Paso 3: una etiqueta grande y editable; con varias, una cuadrícula (clic = editar esa).

    async function previa() {
      const box = $('#etq-previa'), ok = $('#etq-ok'), n = st.sel.length, yo = ++nPrevia;
      $('#etq-avisos').innerHTML = '';
      if (!n || !st.plantilla) { box.className = 'etq-previa ' + C.sub; box.textContent = 'Elija uno o varios tags y una plantilla.'; ok.disabled = true; $('#etq-campos').innerHTML = ''; return; }
      ok.disabled = false;
      if (n > 1) {
        box.className = '';
        box.innerHTML = `<div class="${C.sub}" style="margin-bottom:6px">${n} etiquetas · clic en una para corregir su texto. Las marcadas en naranja tienen algún aviso.</div><div class="etq-minis">${st.sel.map(t =>
          `<button type="button" class="etq-mini ${t === st.actual ? 'activa' : ''}" data-t="${esc(t)}"><img alt="" loading="lazy"><span class="nom">${esc(st.datos[t]?.tag || t)}</span></button>`).join('')}</div>`;
        const io = new IntersectionObserver(es => es.forEach(async e => {
          if (!e.isIntersecting) return; io.unobserve(e.target);
          const t = e.target.dataset.t;
          try {
            const r = await pedir(A + '/vista', post(0, { plantilla_id: st.plantilla.id, tid: t, valores: st.valores[t] || null }));
            if (yo !== nPrevia) return;
            e.target.querySelector('img').src = URL.createObjectURL(await r.blob());
            const av = decodeURIComponent(r.headers.get('X-Avisos') || '');
            if (av) { e.target.classList.add('aviso-et'); e.target.title = av; }
          } catch { }
        }), { root: box.querySelector('.etq-minis') });
        box.querySelectorAll('.etq-mini').forEach(b => { io.observe(b); b.onclick = () => { st.actual = b.dataset.t; box.querySelectorAll('.etq-mini').forEach(x => x.classList.toggle('activa', x === b)); campos(); }; });
        campos(); return;
      }
      const t = st.sel[0];
      try {
        const r = await pedir(A + '/vista', post(0, { plantilla_id: st.plantilla.id, tid: t, valores: st.valores[t] || null }));
        if (yo !== nPrevia) return;
        const url = URL.createObjectURL(await r.blob()), k = Math.min(18, 540 / st.plantilla.ancho_mm);
        box.className = 'etq-previa';
        box.innerHTML = `<img src="${url}" alt="Vista previa" style="width:${st.plantilla.ancho_mm * k}px;height:${st.plantilla.alto_mm * k}px"><div class="${C.sub}">${st.plantilla.ancho_mm} × ${st.plantilla.alto_mm} mm · tamaño real ampliado</div>`;
        const avisos = decodeURIComponent(r.headers.get('X-Avisos') || '').split('\n').filter(Boolean), letra = +r.headers.get('X-Letra-Min');
        if (letra && letra < 4) avisos.push(`La letra más pequeña queda en ${letra.toFixed(1)} pt: puede costar leerla.`);
        $('#etq-avisos').innerHTML = avisos.map(a => `<div class="${C.aviso}">${esc(a)}</div>`).join('');
      } catch (e) { box.innerHTML = `<div class="${C.avisoMal}">${esc(e.message)}</div>`; ok.disabled = true; }
      campos();
    }

    function campos() {
      const c = $('#etq-campos'), t = st.actual;
      if (!t || !st.plantilla) { c.innerHTML = ''; return; }
      const usa = new Set(); for (const e of st.plantilla.elementos) for (const m of (e.texto || '').matchAll(/\{([a-z_]+)\}/g)) if (CAMPOS[m[1]]) usa.add(m[1]);
      const d = st.datos[t] || {}, v = st.valores[t] || {};
      c.innerHTML = usa.size ? `<div class="${C.sub}">${st.sel.length > 1 ? `Corregir la etiqueta de <b>${esc(d.tag || t)}</b>` : 'Puede corregir el texto de esta etiqueta antes de imprimir'} (no cambia los datos del tag):</div>` +
        [...usa].map(k => `<label>${esc(CAMPOS[k])}<input data-k="${k}" value="${esc(v[k] ?? d[k] ?? '')}"></label>`).join('') : '';
      let h; c.querySelectorAll('[data-k]').forEach(i => i.oninput = () => {
        (st.valores[t] ??= {})[i.dataset.k] = i.value; clearTimeout(h);
        h = setTimeout(async () => {
          if (st.sel.length === 1) return previa();
          const b = raiz.querySelector(`.etq-mini[data-t="${CSS.escape(t)}"] img`); if (!b) return;
          try { b.src = URL.createObjectURL(await (await pedir(A + '/vista', post(0, { plantilla_id: st.plantilla.id, tid: t, valores: st.valores[t] }))).blob()); } catch { }
        }, 250);
      });
    }

    async function mandar() {
      const b = $('#etq-ok'), n = st.sel.length; b.disabled = true;
      if (n > 1 && !confirm(`¿Imprimir ${n} etiquetas con la plantilla «${st.plantilla.nombre}»?`)) { b.disabled = false; return; }
      try {
        const r = await json(A + '/imprimir', post(0, { plantilla_id: st.plantilla.id, tid: n === 1 ? st.sel[0] : null, tids: st.sel, valores: st.valores[st.sel[0]] || null, valores_por_tag: st.valores, impresora: $('#etq-imp').value, copias: +$('#etq-copias').value || 1 }));
        o.avisar(n > 1 ? `${r.cantidad || n} etiquetas enviadas a la impresora.` : 'Etiqueta enviada a la impresora.');
        (r.avisos || []).forEach(a => o.avisar(a, true));
      } catch (e) { o.avisar(e.message, true); }
      b.disabled = false;
    }

    /* ================= Diseñar (etiquetadora_disenador.js) ================= */
    async function disenar() {
      await window.EtiquetadoraDisenador.montar($('#etq-cuerpo'), { esc, C, A, pedir, puedeImprimir: o.puedeImprimir, json, post, CAMPOS, EJEMPLO, avisar: o.avisar,
        alGuardar: async () => { st.plantillas = await json(A + '/plantillas'); st.plantilla = st.plantillas.find(p => p.id === st.plantilla?.id) || st.plantillas[0] || null; },
        usar: id => { st.plantilla = st.plantillas.find(p => p.id === id) || st.plantilla; ir('imprimir'); } });
    }

    /* ================= Historial ================= */
    async function historial() {
      const c = $('#etq-cuerpo');
      c.innerHTML = `<section class="${C.tarjeta} etq-hist"><h3>Historial de impresiones</h3><div class="${C.sub}">Cargando…</div></section>`;
      let l; try { l = await json(A + '/historial?limite=200'); } catch (e) { c.querySelector('.etq-hist').innerHTML = `<div class="${C.avisoMal}">${esc(e.message)}</div>`; return; }
      c.querySelector('.etq-hist').innerHTML = `<h3>Historial de impresiones</h3><div class="${C.sub}" style="margin-bottom:8px">Lo impreso desde TRAZA y desde la Estación (las últimas 200). ${o.puedeImprimir ? '«Reimprimir» repite las mismas etiquetas, con el diseño y los datos que tenían.' : 'Para imprimir o reimprimir, use la Etiquetadora de la Estación.'}</div>
        ${l.length ? `<table><thead><tr><th>Fecha</th><th>Quién</th><th>Desde</th><th>Plantilla</th><th>Etiquetas</th><th>Impresora</th><th></th></tr></thead><tbody>${l.map(x => `<tr data-id="${x.id}">
          <td>${fFecha(x.cuando)}</td><td>${esc(x.nombre || x.cuenta)}</td><td>${esc(x.origen || '')}</td><td>${esc(x.plantilla || '')}</td>
          <td><b>${x.cantidad}</b>${x.copias > 1 ? ` × ${x.copias} copias` : ''}<div class="mono">${esc((x.tags || []).join(', '))}${x.cantidad > (x.tags || []).length ? ` y ${x.cantidad - x.tags.length} más` : ''}</div></td>
          <td>${esc(x.impresora || '')}</td><td>${o.puedeImprimir ? `<button class="etq-link" data-re="${x.id}" type="button">Reimprimir</button>` : ''}</td></tr>`).join('')}</tbody></table>`
        : `<div class="${C.sub}">Todavía no se ha impreso ninguna etiqueta.</div>`}`;
      c.querySelectorAll('[data-re]').forEach(b => b.onclick = () => {
        const tr = b.closest('tr'), sig = tr.nextElementSibling;
        if (sig?.classList.contains('etq-re-fila')) { sig.remove(); return; }
        const x = l.find(y => y.id === +b.dataset.re);
        tr.insertAdjacentHTML('afterend', `<tr class="etq-re-fila"><td colspan="7"><div class="etq-reimp"><label>Impresora<select data-imp></select></label>
          <label>Copias<input data-cop type="number" min="1" max="20" value="${x.copias}" style="width:70px"></label>
          <button class="${C.primario}" data-ok type="button">Reimprimir ${x.cantidad} etiqueta${x.cantidad === 1 ? '' : 's'}</button><span class="${C.sub}" data-est></span></div></td></tr>`);
        const f = tr.nextElementSibling; impresoras(f.querySelector('[data-imp]'), f.querySelector('[data-est]'));
        if (x.impresora && [...f.querySelector('[data-imp]').options].some(op => op.value === x.impresora)) f.querySelector('[data-imp]').value = x.impresora;
        f.querySelector('[data-ok]').onclick = async ev => {
          ev.target.disabled = true;
          try {
            const r = await json(`${A}/historial/${x.id}/reimprimir`, post(0, { impresora: f.querySelector('[data-imp]').value, copias: +f.querySelector('[data-cop]').value || 1 }));
            o.avisar(`${r.cantidad} etiqueta${r.cantidad === 1 ? '' : 's'} reimpresa${r.cantidad === 1 ? '' : 's'}.`); (r.avisos || []).forEach(a => o.avisar(a, true));
            historial();
          } catch (e) { o.avisar(e.message, true); ev.target.disabled = false; }
        };
      });
    }
  }

  window.EtiquetadoraUI = { montar };
})();
