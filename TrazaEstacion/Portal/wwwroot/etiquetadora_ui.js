/* Etiquetadora · interfaz. Desde el 28-12-2026 vive solo en la Estación (se enlaza en su wwwroot): plantillas fijas y de esta PC,
   lista de tags de esta PC y últimas impresiones para reimprimir (sin historial).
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
.etq-per { font-size: 10.5px; font-weight: 600; white-space: nowrap; color: var(--etq-acento); border: 1px solid currentColor; border-radius: 8px; padding: 0 6px; margin-left: 4px; }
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
.etq-filtros { display: grid; grid-template-columns: 1fr 1fr; gap: 8px; margin-bottom: 8px; } .etq-filtros .todo { grid-column: 1 / -1; }
.etq-filtros label { display: flex; flex-direction: column; gap: 3px; font-size: 12px; }
.etq-lista { display: flex; flex-direction: column; gap: 1px; max-height: 360px; overflow: auto; border: 1px solid var(--etq-linea); border-radius: 8px; margin: 6px 0; }
.etq-lista label, .etq-lista button { display: flex; gap: 8px; align-items: flex-start; text-align: left; background: transparent; border: 0; padding: 6px 8px; color: inherit; cursor: pointer; font: inherit; font-size: 12.5px; }
.etq-lista label:hover, .etq-lista button:hover { background: var(--etq-suave); }
.etq-lista span { display: flex; flex-direction: column; gap: 1px; min-width: 0; }
.etq-filtros label.etq-chk { flex-direction: row; align-items: center; gap: 7px; font-size: 12.5px; }
.etq-busca { display: flex; flex-direction: column; gap: 6px; }
.etq-fija { height: 340px; max-height: none; margin: 0; overflow-x: hidden; }
.etq-fija span > * { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
.etq-h3 { display: flex; align-items: center; justify-content: space-between; gap: 8px; margin-bottom: 10px; } .etq-h3 h3 { margin: 0; }
.etq-mas { border: 1px solid var(--etq-acento); background: transparent; color: var(--etq-acento); border-radius: 14px; padding: 3px 12px; font: inherit; font-size: 12.5px; font-weight: 600; cursor: pointer; }
.etq-mas:hover { background: color-mix(in srgb, var(--etq-acento) 14%, transparent); }
.etq-x { position: absolute; top: 2px; right: 2px; z-index: 2; width: 22px; height: 22px; border-radius: 50%; border: 1px solid var(--etq-linea); background: var(--panel, #172225); color: inherit; font-size: 14px; line-height: 1; cursor: pointer; display: grid; place-items: center; padding: 0; opacity: .85; }
.etq-x:hover { opacity: 1; color: #e5534b; border-color: #e5534b; }
.etq-una { position: relative; padding: 10px; } .etq-una .etq-x { top: -4px; right: -4px; }
.etq-hist { margin-top: 16px; }
.etq-modal { width: min(1380px, 96vw); max-height: 92vh; padding: 0; border: 1px solid var(--etq-linea, var(--linea)); border-radius: 14px; background: var(--lienzo, #0d1517); color: var(--tinta, inherit); box-shadow: var(--sombra); }
.etq-modal::backdrop { background: rgba(5, 15, 18, .6); }
.etq-modal-cab { display: flex; align-items: center; justify-content: space-between; padding: 12px 18px; border-bottom: 1px solid var(--linea); position: sticky; top: 0; background: var(--lienzo, #0d1517); z-index: 5; } .etq-modal-cab h3 { margin: 0; font-size: 15px; }
.etq-cerrar { border: 0; background: transparent; color: inherit; font-size: 24px; line-height: 1; cursor: pointer; opacity: .7; } .etq-cerrar:hover { opacity: 1; }
.etq-modal-cuerpo { padding: 16px 18px; }
.etq-modal.etq-modal-chico { width: min(1000px, 96vw); }
.etq-rap { display: grid; grid-template-columns: minmax(280px, 1fr) minmax(320px, 1.2fr); gap: 18px; align-items: start; }
@media (max-width: 800px) { .etq-rap { grid-template-columns: 1fr; } }
.etq-rap-form { display: flex; flex-direction: column; gap: 10px; } .etq-rap-form > label, .etq-rap-ops > label { display: flex; flex-direction: column; gap: 3px; font-size: 12.5px; }
.etq-rap-form input:not([type=checkbox]), .etq-rap-form select { width: 100%; box-sizing: border-box; }
.etq-rap-cab, .etq-rap-fila { display: grid; grid-template-columns: minmax(0, 1fr) 84px 26px; gap: 6px; align-items: center; }
.etq-rap-cab { font-size: 11.5px; opacity: .7; margin-bottom: -4px; } .etq-rap-cab span:last-child { text-align: center; font-weight: 700; }
.etq-rap-fila select { width: 100%; box-sizing: border-box; } .etq-rap-neg { display: grid; place-items: center; cursor: pointer; }
.etq-rap-acc { grid-column: 1 / -1; display: flex; gap: 16px; flex-wrap: wrap; }
.etq-rap-ops { display: grid; grid-template-columns: 1fr 1fr; gap: 8px 12px; } .etq-rap-ops > label.etq-chk { flex-direction: row; align-items: center; gap: 7px; }
.etq-lista label.marca, .etq-lista button.marca { background: var(--etq-suave); outline: 1px solid var(--etq-acento); }
.etq-tit { display: flex; gap: 10px; align-items: center; } .etq-tit span { margin-right: auto; } .etq-tit .etq-link { font-size: 11.5px; text-transform: none; letter-spacing: 0; }
.etq-tit { padding: 6px 8px 2px; font-size: 11px; font-weight: 600; text-transform: uppercase; letter-spacing: .04em; opacity: .6; }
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
.etq-mini { position: relative; }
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
    const st = { pest: 'imprimir', sel: [], datos: {}, plantillas: [], plantilla: null, valores: {}, actual: null, imp: { por_defecto: 'M511', impresoras: [] }, filtros: { centrales: [], unidades: [] }, rondas: null };
    let nPrevia = 0; // turno de la vista previa (descarta respuestas viejas)
    const $ = s => raiz.querySelector(s);
    const pedir = async (url, opc = {}) => {
      const r = await fetch(url, { credentials: 'same-origin', cache: 'no-store', ...opc, headers: opc.body ? { 'Content-Type': 'application/json' } : {} });
      if (!r.ok) { let m = `Error ${r.status}`; try { const j = await r.json(); m = j.error || j.message || m; } catch { } throw new Error(m); }
      return r;
    };
    const json = async (u, x) => (await pedir(u, x)).json();
    const post = (u, b) => ({ method: 'POST', body: JSON.stringify(b) });

    // 28-12-2026: una sola página (tags, plantilla y vista previa; abajo las últimas impresiones). El diseñador se abre en una ventana desde «Más».
    raiz.innerHTML = `<div class="etq ${C.sub === 'tenue' ? 'etq-tz' : ''}"><div id="etq-cuerpo"></div></div>`;
    try { [st.plantillas, st.imp, st.filtros] = await Promise.all([json(A + '/plantillas'), o.puedeImprimir ? json(A + '/impresoras').catch(() => st.imp) : st.imp, json(A + '/filtros').catch(() => st.filtros)]); }
    catch (e) { $('#etq-cuerpo').innerHTML = `<div class="${C.avisoMal}">${esc(e.message)}</div>`; return; }
    st.plantilla = st.plantillas[0] || null;
    imprimir();
    if (o.tid) await agregar([o.tid], true);

    /* ================= Imprimir ================= */
    function imprimir() {
      $('#etq-cuerpo').innerHTML = `<div class="etq-grid">
        <section class="${C.tarjeta} etq-c etq-c1"><div class="etq-h3"><h3>1 · Tags</h3><button class="etq-mas" id="etq-rapida" type="button" title="Imprimir un texto cualquiera, sin tag y sin plantilla">✎ Etiqueta rápida</button></div>
          <div id="etq-elegir"></div>
          <div class="etq-sel"><div class="etq-sel-cab"><b id="etq-n"></b><button class="etq-link" id="etq-limpiar" type="button">Quitar todos</button></div><div class="etq-chips" id="etq-chips"></div></div></section>
        <section class="${C.tarjeta} etq-c"><div class="etq-h3"><h3>2 · Plantilla</h3><button class="etq-mas" id="etq-mas" type="button" title="Crear, duplicar, editar o borrar plantillas">＋ Más</button></div><div class="etq-pls" id="etq-pls"></div></section>
        <section class="${C.tarjeta} etq-c etq-vista"><h3>3 · Vista previa e impresión</h3>
          <div id="etq-previa"></div><div class="etq-avisos" id="etq-avisos"></div><div class="etq-campos" id="etq-campos"></div>
          <div class="etq-imprimir"><label>Impresora <select id="etq-imp"></select></label><label>Copias <input id="etq-copias" type="number" min="1" max="20" value="1"></label>
            <button class="${C.primario}" id="etq-ok" type="button" disabled>Imprimir</button></div>
          <div class="${C.sub}" id="etq-estimp"></div></section></div>
        <section class="${C.tarjeta} etq-hist" id="etq-ult"></section>`;
      $('#etq-limpiar').onclick = () => { st.sel = []; st.valores = {}; st.actual = null; cambio(); };
      $('#etq-ok').onclick = mandar;
      $('#etq-mas').onclick = disenar;
      $('#etq-rapida').onclick = rapida;
      impresoras($('#etq-imp'), $('#etq-estimp'));
      elegir(); cambio(); ultimas();
    }
    function impresoras(sel, est) {
      const l = st.imp.impresoras || [];
      sel.innerHTML = l.length ? l.map(i => `<option value="${esc(i.nombre)}" ${i.nombre === st.imp.por_defecto ? 'selected' : ''}>${esc(i.nombre)}${i.instalada ? ` · ${i.ancho_mm} × ${i.alto_mm} mm` : ' · no instalada'}</option>`).join('')
        : `<option value="${esc(st.imp.por_defecto)}">${esc(st.imp.por_defecto)}</option>`;
      const pinta = () => { if (!est) return; const i = l.find(x => x.nombre === sel.value);
        est.innerHTML = !i ? 'No se encontró ninguna impresora de etiquetas instalada en esta PC.' : i.mensaje ? `<span class="etq-err">${esc(i.mensaje)}</span>` : `${esc(i.nombre)} lista · cartucho de ${i.ancho_mm} × ${i.alto_mm} mm`; };
      sel.onchange = pinta; pinta();
    }
    function fila(t) { return `<b class="mono">${esc(t.tag)}</b><span class="${C.sub}">${esc([t.tid, t.central, t.unidad].filter(Boolean).join(' · '))}${t.descripcion ? ' · ' + esc(t.descripcion) : ''}</span>`; }
    // Atajo rápido: los últimos 8 tags elegidos con «Un tag», guardados en este navegador.
    function recientes(t) {
      let l = []; try { l = JSON.parse(localStorage.getItem('etq-recientes') || '[]'); } catch { }
      if (t?.tid) { l = [t, ...l.filter(x => x.tid !== t.tid)].slice(0, 8); try { localStorage.setItem('etq-recientes', JSON.stringify(l)); } catch { } }
      return l;
    }
    function opciones(l, v, todas) { return `<option value="">${todas}</option>` + l.map(x => `<option ${x === v ? 'selected' : ''}>${esc(x)}</option>`).join(''); }

    // Paso 1 (28-12-2026): un solo buscador. Filtros arriba (central, unidad, herramienta y ronda) y debajo una lista fija
    // con casillas: se marcan algunos o todos y quedan elegidos al momento (abajo, los elegidos). Sin texto ni filtros: los usados hace poco.
    async function elegir() {
      const c = $('#etq-elegir');
      const f = st.filtroUno ??= { central: '', unidad: '', magnitud: '', ronda: '', aprobados: true };
      c.innerHTML = `<div class="etq-filtros">
          <label>Central<select id="etq-uc" class="ancho">${opciones(st.filtros.centrales, f.central, 'Todas')}</select></label>
          <label>Unidad<select id="etq-uu" class="ancho">${opciones(st.filtros.unidades, f.unidad, 'Todas')}</select></label>
          <label>Herramienta<select id="etq-um" class="ancho"><option value="">Todas</option><option value="temperatura" ${f.magnitud === 'temperatura' ? 'selected' : ''}>Temperatura</option><option value="presion" ${f.magnitud === 'presion' ? 'selected' : ''}>Presión</option></select></label>
          <label>Ronda<select id="etq-ur" class="ancho"><option value="">Ninguna</option></select></label>
          <label class="todo etq-chk" id="etq-uap" hidden><input type="checkbox" id="etq-ua" ${f.aprobados ? 'checked' : ''}> Solo los tags con prueba aprobada en la ronda</label></div>
        <div class="etq-busca"><input id="etq-q" type="search" placeholder="Buscar tag por nombre, TG- o descripción…" autocomplete="off">
          <div class="etq-lista etq-fija" id="etq-res"></div></div>`;
      const q = $('#etq-q'), r = $('#etq-res'), selR = $('#etq-ur');
      let turno = 0, h, vistos = {}, lista = [];
      const rondaTags = {};   // ronda|herramienta -> tags (se piden a TRAZA una vez)

      // Rondas: se piden a TRAZA al abrir; si no responde, el filtro queda solo con «Ninguna».
      const pintarRondas = () => { selR.innerHTML = '<option value="">Ninguna</option>' + (st.rondas || []).map(x => `<option value="${x.id}" ${String(x.id) === f.ronda ? 'selected' : ''}>${esc(x.nombre)} · ${esc(x.central)}${x.estado === 'cerrada' ? ' (cerrada)' : ''}</option>`).join(''); $('#etq-uap').hidden = !f.ronda; };
      pintarRondas();
      if (!st.rondas) json(o.rondas).then(l => { st.rondas = l.sort((a, b) => String(b.inicio).localeCompare(String(a.inicio))); pintarRondas(); }).catch(() => { st.rondas = []; selR.title = 'TRAZA no respondió: no se pudieron traer las rondas.'; });

      async function deRonda() {
        const ron = (st.rondas || []).find(x => String(x.id) === f.ronda);
        const mags = f.magnitud ? [f.magnitud] : ['temperatura', 'presion'];
        const ls = await Promise.all(mags.map(m => rondaTags[f.ronda + '|' + m] ??= json(o.rondaTags(f.ronda, m)).then(d => d.tags || []).catch(() => [])));
        const texto = q.value.trim().toUpperCase(), vist = new Set();
        return ls.flat().filter(t => !vist.has(t.tid) && vist.add(t.tid))
          .filter(t => !f.aprobados || t.estado_ronda === 'aprobada')
          .map(t => ({ tid: t.tid, tag: t.tag, central: ron?.central, unidad: t.unidad_gen, descripcion: t.descripcion }))
          .filter(t => (!f.central || t.central === f.central) && (!f.unidad || t.unidad === f.unidad) && (!texto || `${t.tid} ${t.tag} ${t.descripcion}`.toUpperCase().includes(texto)))
          .sort((a, b) => String(a.tag).localeCompare(String(b.tag)));
      }

      const casilla = t => `<label data-tid="${esc(t.tid)}"><input type="checkbox" tabindex="-1" ${st.sel.includes(t.tid) ? 'checked' : ''}><span>${fila(t)}</span></label>`;
      const tit = (s, todos) => `<div class="etq-tit"><span>${s}</span>${todos ? '<button type="button" class="etq-link" data-todos>Marcar todos</button><button type="button" class="etq-link" data-ninguno>Desmarcar</button>' : ''}</div>`;
      async function mostrar() {
        const n = ++turno, texto = q.value.trim(), hayFiltro = f.central || f.unidad || f.magnitud;
        let l, cab;
        if (f.ronda) { l = await deRonda(); cab = `${l.length} tag${l.length === 1 ? '' : 's'} de la ronda${f.aprobados ? ' con prueba aprobada' : ''}`; }
        else {
          l = await json(A + '/tags?' + new URLSearchParams({ central: f.central, unidad: f.unidad, magnitud: f.magnitud, q: texto, limite: texto || hayFiltro ? 1000 : 60 })).catch(() => []);
          cab = texto || hayFiltro ? (l.length >= 1000 ? 'Los primeros 1000 tags' : `${l.length} tag${l.length === 1 ? '' : 's'}`) : 'Todos los tags (escriba o use un filtro)';
        }
        if (n !== turno) return;
        l.forEach(t => vistos[t.tid] = t);
        const rec = !texto && !hayFiltro && !f.ronda ? recientes() : [];
        rec.forEach(t => vistos[t.tid] = t);
        lista = l.filter(t => !rec.some(x => x.tid === t.tid));
        r.innerHTML = (rec.length ? tit('Usados hace poco') + rec.map(casilla).join('') : '')
          + (l.length ? tit(cab, texto || hayFiltro || f.ronda) + lista.map(casilla).join('') : `<div class="${C.sub}" style="padding:8px">${f.ronda && f.aprobados ? 'La ronda no tiene tags con prueba aprobada (con estos filtros).' : 'Sin resultados.'}</div>`);
        r.hidden = false;
        r.querySelectorAll('label[data-tid]').forEach(b => { b.onmousedown = ev => { ev.preventDefault(); marcar(b); }; b.onclick = ev => ev.preventDefault(); });
        r.querySelector('[data-todos]')?.addEventListener('mousedown', ev => { ev.preventDefault(); poner(lista.map(t => t.tid), true); });
        r.querySelector('[data-ninguno]')?.addEventListener('mousedown', ev => { ev.preventDefault(); poner(lista.map(t => t.tid), false); });
      }
      // Marcar = queda elegido; desmarcar = se quita. La lista sigue abierta para marcar más.
      function marcar(b) { const tid = b.dataset.tid, si = !st.sel.includes(tid); if (si) recientes(vistos[tid]); poner([tid], si); }
      async function poner(tids, si) {
        if (si) await agregar(tids);
        else { const fuera = new Set(tids); st.sel = st.sel.filter(x => !fuera.has(x)); tids.forEach(t => delete st.valores[t]); if (fuera.has(st.actual)) st.actual = st.sel[0] || null; cambio(); }
        r.querySelectorAll('label[data-tid]').forEach(b => b.querySelector('input').checked = st.sel.includes(b.dataset.tid));
      }
      st.refrescarLista = () => { if (!r.hidden) r.querySelectorAll('label[data-tid]').forEach(b => b.querySelector('input').checked = st.sel.includes(b.dataset.tid)); };

      q.oninput = () => { clearTimeout(h); h = setTimeout(mostrar, 150); };
      q.onkeydown = e => {
        const bs = [...r.querySelectorAll('label[data-tid]')], i = bs.findIndex(b => b.classList.contains('marca'));
        if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
          e.preventDefault(); if (!bs.length) return;
          const j = e.key === 'ArrowDown' ? Math.min(bs.length - 1, i + 1) : Math.max(0, i - 1);
          bs.forEach(b => b.classList.remove('marca')); bs[j].classList.add('marca'); bs[j].scrollIntoView({ block: 'nearest' });
        }
        if (e.key === 'Enter') { const m = r.querySelector('.marca') || (bs.length === 1 ? bs[0] : null); if (m) { e.preventDefault(); marcar(m); } }
      };
      [['#etq-uc', 'central'], ['#etq-uu', 'unidad'], ['#etq-um', 'magnitud'], ['#etq-ur', 'ronda']].forEach(([s, k]) => $(s).onchange = e => { f[k] = e.target.value; $('#etq-uap').hidden = !f.ronda; mostrar(); });
      $('#etq-ua').onchange = e => { f.aprobados = e.target.checked; mostrar(); };
      mostrar();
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

    // Quitar un tag de la selección: desde su «×» abajo de la lista o desde la «×» de su etiqueta en la vista previa.
    function quitar(t) { st.sel = st.sel.filter(x => x !== t); delete st.valores[t]; if (st.actual === t) st.actual = st.sel[0] || null; cambio(); }

    function cambio() {
      const n = st.sel.length;
      $('#etq-n').textContent = n ? `${n} etiqueta${n === 1 ? '' : 's'} para imprimir` : 'Todavía no hay tags elegidos';
      $('#etq-limpiar').hidden = !n;
      $('#etq-chips').innerHTML = st.sel.map(t => `<span class="etq-chip" title="${esc(st.datos[t]?.descripcion || '')}">${esc(st.datos[t]?.tag || t)}<button type="button" data-q="${esc(t)}" title="Quitar">×</button></span>`).join('');
      $('#etq-chips').querySelectorAll('[data-q]').forEach(b => b.onclick = () => quitar(b.dataset.q));
      if (n === 1) st.actual = st.sel[0];
      $('#etq-ok').textContent = n > 1 ? `Imprimir ${n} etiquetas` : 'Imprimir';
      plantillas(); previa(); st.refrescarLista?.();
    }

    // Paso 2: plantillas con miniatura (con el primer tag elegido o con un ejemplo).
    function plantillas() {
      const c = $('#etq-pls'), t = st.sel[0];
      c.innerHTML = st.plantillas.map(p => `<button type="button" class="etq-pl ${p.id === st.plantilla?.id ? 'activa' : ''}" data-id="${p.id}"><img alt="" data-mini="${p.id}">
        <b>${esc(p.nombre)}${p.oficial ? '' : ' <span class="etq-per">De esta PC</span>'}</b><span class="${C.sub}">${esc(p.descripcion || '')} · ${p.ancho_mm} × ${p.alto_mm} mm</span></button>`).join('') || `<div class="${C.sub}">No hay plantillas.</div>`;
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
          `<div role="button" tabindex="0" class="etq-mini ${t === st.actual ? 'activa' : ''}" data-t="${esc(t)}"><button type="button" class="etq-x" data-x="${esc(t)}" title="Quitar esta etiqueta" aria-label="Quitar esta etiqueta">×</button><img alt="" loading="lazy"><span class="nom">${esc(st.datos[t]?.tag || t)}</span></div>`).join('')}</div>`;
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
        box.querySelectorAll('[data-x]').forEach(x => x.onclick = ev => { ev.stopPropagation(); quitar(x.dataset.x); });
        box.querySelectorAll('.etq-mini').forEach(b => { io.observe(b); b.onkeydown = ev => { if (ev.key === 'Enter' || ev.key === ' ') { ev.preventDefault(); b.click(); } }; b.onclick = () => { st.actual = b.dataset.t; box.querySelectorAll('.etq-mini').forEach(x => x.classList.toggle('activa', x === b)); campos(); }; });
        campos(); return;
      }
      const t = st.sel[0];
      try {
        const r = await pedir(A + '/vista', post(0, { plantilla_id: st.plantilla.id, tid: t, valores: st.valores[t] || null }));
        if (yo !== nPrevia) return;
        const url = URL.createObjectURL(await r.blob()), k = Math.min(18, 540 / st.plantilla.ancho_mm);
        box.className = 'etq-previa';
        box.innerHTML = `<div class="etq-una"><button type="button" class="etq-x" data-x="${esc(t)}" title="Quitar esta etiqueta" aria-label="Quitar esta etiqueta">×</button><img src="${url}" alt="Vista previa" style="width:${st.plantilla.ancho_mm * k}px;height:${st.plantilla.alto_mm * k}px"></div><div class="${C.sub}">${st.plantilla.ancho_mm} × ${st.plantilla.alto_mm} mm · tamaño real ampliado</div>`;
        box.querySelector('[data-x]').onclick = () => quitar(t);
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
      b.disabled = false; ultimas();
    }

    /* ================= Etiqueta rápida (28-12-2026): un texto cualquiera, sin tag y sin plantilla ================= */
    // Hasta 3 renglones; la letra se achica sola para que quepa. No se guarda como plantilla; queda en «Últimas impresiones» para reimprimir.
    function rapida() {
      const imp = (st.imp.impresoras || []).find(i => i.nombre === st.imp.por_defecto && i.instalada);
      const cart = imp?.ancho_mm ? `${imp.ancho_mm}x${imp.alto_mm}` : '25.4x12.7';
      const tam = [...new Set([cart, '25.4x12.7', '25.4x25.4', '38.1x19.1', '50.8x25.4'])];
      const d = document.createElement('dialog'); d.className = 'etq-modal etq-modal-chico ' + (C.sub === 'tenue' ? 'etq-tz' : '');
      d.innerHTML = `<div class="etq-modal-cab"><h3>Etiqueta rápida</h3><button type="button" class="etq-cerrar" title="Cerrar" aria-label="Cerrar">×</button></div>
        <div class="etq-modal-cuerpo etq"><div class="etq-rap">
          <div class="etq-rap-form">
            <div class="${C.sub}">Escriba lo que quiera imprimir. No hace falta elegir un tag ni una plantilla. Con la letra en «Auto», se achica sola para que quepa.</div>
            <div class="etq-rap-cab"><span>Texto</span><span>Letra</span><span title="Negrita">N</span></div>
            ${[0, 1, 2].map(i => `<div class="etq-rap-fila">
              <input data-l="${i}" maxlength="120" aria-label="Renglón ${i + 1}" placeholder="${i === 0 ? 'Renglón 1 · por ejemplo: VÁLVULA DE ALIVIO' : `Renglón ${i + 1} (opcional)`}" ${i === 0 ? 'autofocus' : ''}>
              <select data-pt="${i}" aria-label="Tamaño de letra del renglón ${i + 1}"><option value="">Auto</option>${[4, 5, 6, 7, 8, 9, 10, 11, 12, 14, 16, 18, 20, 24, 28].map(n => `<option value="${n}">${n} pt</option>`).join('')}</select>
              <label class="etq-rap-neg" title="Negrita"><input type="checkbox" data-n="${i}" ${i === 0 ? 'checked' : ''} aria-label="Renglón ${i + 1} en negrita"></label></div>`).join('')}
            <div class="etq-rap-ops">
              <label>Tamaño de la etiqueta<select data-o="tam">${tam.map(t => { const [w, h] = t.split('x'); return `<option value="${t}">${w.replace('.', ',')} × ${h.replace('.', ',')} mm${t === cart && imp ? ' (cartucho puesto)' : ''}</option>`; }).join('')}</select></label>
              <label>Margen<select data-o="margen"><option value="">Auto</option>${[0.5, 1, 1.5, 2, 2.5, 3, 4].map(n => `<option value="${n}">${String(n).replace('.', ',')} mm</option>`).join('')}</select></label>
              <label>Alineación<select data-o="al"><option value="izq">Izquierda</option><option value="centro" selected>Centro</option><option value="der">Derecha</option></select></label>
              <label>Código QR<select data-o="qr"><option value="">Sin QR</option><option value="1">Con el renglón 1</option><option value="todo">Con todo el texto</option></select></label>
              <label class="etq-chk"><input type="checkbox" data-o="marco"> Con marco</label>
              <label class="etq-chk"><input type="checkbox" data-o="sep"> Línea bajo el renglón 1</label>
              <label class="etq-chk"><input type="checkbox" data-o="mayus"> Todo en mayúsculas</label>
              <div class="etq-rap-acc"><button type="button" class="etq-link" id="etq-rap-hoy" title="Escribe {hoy} donde está el cursor: se imprime la fecha del día">📅 Insertar la fecha de hoy</button><button type="button" class="etq-link" id="etq-rap-limpiar">Borrar todo</button></div>
            </div></div>
          <div class="etq-rap-vista"><div class="etq-previa" id="etq-rap-previa"><span class="${C.sub}">Escriba el texto para ver la etiqueta.</span></div><div class="etq-avisos" id="etq-rap-avisos"></div>
            <div class="etq-imprimir"><label>Impresora <select id="etq-rap-imp"></select></label><label>Copias <input id="etq-rap-cop" type="number" min="1" max="20" value="1"></label>
              <button class="${C.primario}" id="etq-rap-ok" type="button" disabled>Imprimir</button></div><div class="${C.sub}" id="etq-rap-est"></div></div>
        </div></div>`;
      document.body.appendChild(d);
      const q = s => d.querySelector(s);
      q('.etq-cerrar').onclick = () => d.close();
      d.addEventListener('close', () => d.remove());
      impresoras(q('#etq-rap-imp'), q('#etq-rap-est'));
      // El diseño se arma aquí. Los renglones con texto se reparten el alto (dentro del margen) según su letra:
      // con «Auto» el primero pesa más y la letra se achica para que quepa; con un tamaño fijo se usa ese y, si no cabe, se avisa.
      const diseno = () => {
        const [w, h] = q('[data-o=tam]').value.split('x').map(Number), al = q('[data-o=al]').value;
        const mSel = q('[data-o=margen]').value, m = mSel ? Math.min(+mSel, h / 2 - 1, w / 2 - 1) : Math.max(0.8, Math.min(w, h) * 0.06);
        const mayus = q('[data-o=mayus]').checked, qr = q('[data-o=qr]').value, sep = q('[data-o=sep]').checked;
        const ls = [0, 1, 2].map(i => { const t = q(`[data-l="${i}"]`).value.trim(); return { t: mayus ? t.toUpperCase().replace('{HOY}', '{hoy}') : t, pt: +q(`[data-pt="${i}"]`).value || 0, neg: q(`[data-n="${i}"]`).checked, i }; }).filter(x => x.t);
        const alto = h - 2 * m, elementos = [];
        // QR a la izquierda (cuadrado, centrado en el alto); el texto ocupa el resto.
        let x0 = m;
        if (qr && ls.length) {
          const lado = Math.min(alto, (w - 2 * m) * 0.42);   // a lo más el 42 % del ancho: el texto siempre tiene lugar
          elementos.push({ tipo: 'qr', texto: qr === 'todo' ? ls.map(x => x.t).join(' ') : ls[0].t, x: m, y: m + (alto - lado) / 2, w: lado, h: lado }); x0 = m + lado + Math.max(0.6, m);
        }
        const ancho = w - x0 - m, sepH = sep && ls.length > 1 ? 0.6 : 0;
        const pesos = ls.map((x, k) => x.pt || (k === 0 ? 10 : 6.5)), suma = pesos.reduce((a, b) => a + b, 0);
        let y = m;
        ls.forEach((x, k) => {
          const hh = (alto - sepH) * pesos[k] / suma, auto = Math.min(36, hh / 0.3528 * 0.8);
          elementos.push({ tipo: 'texto', texto: x.t, x: x0, y, w: ancho, h: hh, pt: x.pt || auto, pt_min: x.pt || 3.5, negrita: x.neg, alinear: al, lineas: ls.length === 1 ? 3 : 2 });
          y += hh;
          if (k === 0 && sepH) { elementos.push({ tipo: 'linea', x: x0, y: y + sepH / 2, w: ancho, h: 0, grosor: 0.2 }); y += sepH; }
        });
        return { id: 0, nombre: 'Etiqueta rápida', ancho_mm: w, alto_mm: h, marco: q('[data-o=marco]').checked, elementos };
      };
      let turno = 0, h;
      const ver = async () => {
        const p = diseno(), n = ++turno, box = q('#etq-rap-previa');
        q('#etq-rap-ok').disabled = !p.elementos.length; q('#etq-rap-avisos').innerHTML = '';
        if (!p.elementos.length) { box.innerHTML = `<span class="${C.sub}">Escriba el texto para ver la etiqueta.</span>`; return; }
        try {
          const r = await pedir(A + '/vista', post(0, { plantilla: p }));
          if (n !== turno) return;
          const k = Math.min(14, 420 / p.ancho_mm);
          box.innerHTML = `<img src="${URL.createObjectURL(await r.blob())}" alt="Vista previa" style="width:${p.ancho_mm * k}px;height:${p.alto_mm * k}px"><div class="${C.sub}">${String(p.ancho_mm).replace('.', ',')} × ${String(p.alto_mm).replace('.', ',')} mm · tamaño real ampliado</div>`;
          const av = decodeURIComponent(r.headers.get('X-Avisos') || '').split('\n').filter(Boolean), letra = +r.headers.get('X-Letra-Min');
          if (letra && letra < 4) av.push(`La letra más pequeña queda en ${letra.toFixed(1)} pt: puede costar leerla. Acorte el texto o use una etiqueta más grande.`);
          q('#etq-rap-avisos').innerHTML = av.map(a => `<div class="${C.aviso}">${esc(a)}</div>`).join('');
        } catch (e) { if (n === turno) box.innerHTML = `<div class="${C.avisoMal}">${esc(e.message)}</div>`; }
      };
      d.querySelectorAll('[data-l]').forEach(i => i.oninput = () => { clearTimeout(h); h = setTimeout(ver, 250); });
      d.querySelectorAll('[data-o], [data-pt], [data-n]').forEach(i => i.onchange = () => { guardar(); ver(); });
      // Se recuerda lo último que se usó en esta PC (textos y opciones), para repetir una etiqueta parecida.
      const ctrls = [...d.querySelectorAll('[data-l], [data-pt], [data-n], [data-o]')];
      const clave = c => c.dataset.l != null ? 'l' + c.dataset.l : c.dataset.pt != null ? 'pt' + c.dataset.pt : c.dataset.n != null ? 'n' + c.dataset.n : 'o' + c.dataset.o;
      function guardar() { try { localStorage.setItem('etq-rapida', JSON.stringify(Object.fromEntries(ctrls.map(c => [clave(c), c.type === 'checkbox' ? c.checked : c.value])))); } catch { } }
      try {
        const g = JSON.parse(localStorage.getItem('etq-rapida') || 'null');
        if (g) ctrls.forEach(c => { const v = g[clave(c)]; if (v === undefined) return; if (c.type === 'checkbox') c.checked = !!v; else if (c.tagName !== 'SELECT' || [...c.options].some(op => op.value === v)) c.value = v; });
      } catch { }
      d.querySelectorAll('[data-l]').forEach(i => i.addEventListener('input', guardar));
      let ultimo = q('[data-l="0"]');
      d.querySelectorAll('[data-l]').forEach(i => i.addEventListener('focus', () => ultimo = i));
      q('#etq-rap-hoy').onclick = () => {
        const i = ultimo, a = i.selectionStart ?? i.value.length, b = i.selectionEnd ?? a;
        i.value = (i.value.slice(0, a) + '{hoy}' + i.value.slice(b)).slice(0, 120); i.focus(); i.setSelectionRange(a + 5, a + 5); guardar(); ver();
      };
      q('#etq-rap-limpiar').onclick = () => { d.querySelectorAll('[data-l]').forEach(i => i.value = ''); guardar(); ver(); q('[data-l="0"]').focus(); };
      q('#etq-rap-ok').onclick = async ev => {
        const p = diseno(); if (!p.elementos.length) return; ev.target.disabled = true;
        try {
          const r = await json(A + '/imprimir', post(0, { plantilla: p, tid: null, impresora: q('#etq-rap-imp').value, copias: +q('#etq-rap-cop').value || 1 }));
          o.avisar('Etiqueta enviada a la impresora.'); (r.avisos || []).forEach(a => o.avisar(a, true));
          ultimas(); d.close();
        } catch (e) { o.avisar(e.message, true); ev.target.disabled = false; }
      };
      d.showModal(); ver();
    }

    /* ================= Plantillas: «Más» abre el diseñador (etiquetadora_disenador.js) en una ventana ================= */
    async function disenar() {
      const d = document.createElement('dialog'); d.className = 'etq-modal ' + (C.sub === 'tenue' ? 'etq-tz' : '');
      d.innerHTML = `<div class="etq-modal-cab"><h3>Plantillas</h3><button type="button" class="etq-cerrar" title="Cerrar" aria-label="Cerrar">×</button></div><div class="etq-modal-cuerpo etq"></div>`;
      document.body.appendChild(d);
      const cerrar = () => { d.close(); };
      d.querySelector('.etq-cerrar').onclick = cerrar;
      d.addEventListener('close', () => { d.remove(); plantillas(); previa(); });
      d.showModal();
      await window.EtiquetadoraDisenador.montar(d.querySelector('.etq-modal-cuerpo'), { esc, C, A, pedir, puedeImprimir: o.puedeImprimir, json, post, CAMPOS, EJEMPLO, avisar: o.avisar,
        alGuardar: async () => { st.plantillas = await json(A + '/plantillas'); st.plantilla = st.plantillas.find(p => p.id === st.plantilla?.id) || st.plantillas[0] || null; },
        usar: id => { st.plantilla = st.plantillas.find(p => p.id === id) || st.plantilla; cerrar(); } });
    }

    /* ================= Últimas impresiones de esta PC, abajo (28-12-2026: no es un historial; solo sirve para reimprimir) ================= */
    async function ultimas() {
      const c = $('#etq-ult'); if (!c) return;
      if (!c.innerHTML) c.innerHTML = `<h3>Últimas impresiones</h3><div class="${C.sub}">Cargando…</div>`;
      let l; try { l = await json(A + '/ultimas'); } catch (e) { c.innerHTML = `<h3>Últimas impresiones</h3><div class="${C.avisoMal}">${esc(e.message)}</div>`; return; }
      c.innerHTML = `<h3>Últimas impresiones</h3><div class="${C.sub}" style="margin-bottom:8px">Las últimas 50 impresiones de esta PC, para volver a imprimirlas. «Reimprimir» repite las mismas etiquetas, con el diseño y los datos que tenían.</div>
        ${l.length ? `<table><thead><tr><th>Fecha</th><th>Plantilla</th><th>Etiquetas</th><th>Impresora</th><th></th></tr></thead><tbody>${l.map(x => `<tr data-id="${x.id}">
          <td>${fFecha(x.cuando)}</td><td>${esc(x.plantilla || '')}</td>
          <td><b>${x.cantidad}</b>${x.copias > 1 ? ` × ${x.copias} copias` : ''}<div class="mono">${esc((x.tags || []).join(', '))}${x.cantidad > (x.tags || []).length ? ` y ${x.cantidad - x.tags.length} más` : ''}</div></td>
          <td>${esc(x.impresora || '')}</td><td><button class="etq-link" data-re="${x.id}" type="button">Reimprimir</button></td></tr>`).join('')}</tbody></table>`
        : `<div class="${C.sub}">Todavía no se ha impreso ninguna etiqueta en esta PC.</div>`}`;
      c.querySelectorAll('[data-re]').forEach(b => b.onclick = () => {
        const tr = b.closest('tr'), sig = tr.nextElementSibling;
        if (sig?.classList.contains('etq-re-fila')) { sig.remove(); return; }
        const x = l.find(y => y.id === +b.dataset.re);
        tr.insertAdjacentHTML('afterend', `<tr class="etq-re-fila"><td colspan="5"><div class="etq-reimp"><label>Impresora<select data-imp></select></label>
          <label>Copias<input data-cop type="number" min="1" max="20" value="${x.copias}" style="width:70px"></label>
          <button class="${C.primario}" data-ok type="button">Reimprimir ${x.cantidad} etiqueta${x.cantidad === 1 ? '' : 's'}</button><span class="${C.sub}" data-est></span></div></td></tr>`);
        const f = tr.nextElementSibling; impresoras(f.querySelector('[data-imp]'), f.querySelector('[data-est]'));
        if (x.impresora && [...f.querySelector('[data-imp]').options].some(op => op.value === x.impresora)) f.querySelector('[data-imp]').value = x.impresora;
        f.querySelector('[data-ok]').onclick = async ev => {
          ev.target.disabled = true;
          try {
            const r = await json(`${A}/ultimas/${x.id}/reimprimir`, post(0, { impresora: f.querySelector('[data-imp]').value, copias: +f.querySelector('[data-cop]').value || 1 }));
            o.avisar(`${r.cantidad} etiqueta${r.cantidad === 1 ? '' : 's'} reimpresa${r.cantidad === 1 ? '' : 's'}.`); (r.avisos || []).forEach(a => o.avisar(a, true));
            ultimas();
          } catch (e) { o.avisar(e.message, true); ev.target.disabled = false; }
        };
      });
    }
  }

  window.EtiquetadoraUI = { montar };
})();
