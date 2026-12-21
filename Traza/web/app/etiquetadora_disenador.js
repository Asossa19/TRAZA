/* TRAZA · Etiquetadora · DISEÑADOR LIBRE (fase 3, 21-12-2026), compartido por TRAZA y la Estación (lo abre etiquetadora_ui.js).
   El lienzo muestra la etiqueta dibujada por el motor que imprime y, encima, un recuadro por elemento para moverlo y dimensionarlo:
   lo que se ve es lo que sale. Lo que se está diseñando queda como borrador en este navegador hasta que se guarda o se descarta. */
(function () {
  const TIPOS = { texto: 'Texto', qr: 'Código QR', barras: 'Código de barras', logo: 'Logo', linea: 'Línea', rect: 'Recuadro' };
  const TAMANOS = [[25.4, 12.7, 'M4-131-499 · 25,4 × 12,7 mm'], [38.1, 19.1, '38,1 × 19,1 mm'], [50.8, 25.4, '50,8 × 25,4 mm'], [76.2, 48, '76,2 × 48 mm']];
  const CODIGOS = [['{tid} {tag}', 'TG- y nombre'], ['{tid}', 'Solo el TG-'], ['{tag}', 'Solo el nombre'], ['{tid};{tag};{fecha_verificacion};{vence}', 'TG-, nombre y verificación']];
  const BORRADOR = 'etiquetadora-borrador';
  const r1 = v => Math.round(v * 10) / 10;
  const copia = x => JSON.parse(JSON.stringify(x));

  async function montar(cont, x) {
    const { esc, C, A, pedir, json, post, avisar, CAMPOS, EJEMPLO, alGuardar, usar, puedeImprimir } = x;
    const $ = s => cont.querySelector(s);
    let info;
    const leerBorrador = () => { try { return JSON.parse(localStorage.getItem(BORRADOR)); } catch { return null; } };
    const soltarBorrador = () => { try { localStorage.removeItem(BORRADOR); } catch { } };
    await lista();

    /* ================= Lista de plantillas ================= */
    async function lista() {
      cont.innerHTML = `<div class="${C.sub}">Cargando…</div>`;
      try { info = await json(A + '/disenador'); }
      catch (e) { cont.innerHTML = `<div class="${C.avisoMal}">${esc(e.message)}</div><div class="${C.sub}">Para diseñar hace falta que TRAZA responda.${puedeImprimir ? ' Imprimir sigue funcionando.' : ''}</div>`; return; }
      const b = leerBorrador();
      const ficha = p => `<article class="etd-ficha" data-id="${p.id}"><div class="etd-mini"><img alt=""></div><b>${esc(p.nombre)}</b>
        <span class="${C.sub}">${esc(p.descripcion || '')}${p.descripcion ? ' · ' : ''}${p.ancho_mm} × ${p.alto_mm} mm${!p.oficial && !p.editable ? ` · de ${esc(p.dueno)}` : ''}</span>
        <div class="etd-acc">${p.editable ? '<button class="etq-link" data-a="editar">Editar</button>' : ''}<button class="etq-link" data-a="duplicar">Duplicar</button>
        ${info.admin && !p.oficial ? '<button class="etq-link" data-a="oficial">Hacer oficial</button>' : ''}${info.admin && p.oficial && p.dueno ? '<button class="etq-link" data-a="personal">Volver personal</button>' : ''}
        ${p.editable ? '<button class="etq-link etq-err" data-a="eliminar">Eliminar</button>' : ''}</div></article>`;
      const grupo = (t, l, vacio) => l.length || vacio ? `<h3>${t}</h3>${l.length ? `<div class="etd-lista">${l.map(ficha).join('')}</div>` : `<div class="${C.sub}" style="margin-bottom:20px">${vacio}</div>`}` : '';
      cont.innerHTML = `<section class="${C.tarjeta} etq-c">
        <div class="etd-cab"><span class="${C.sub}">Las oficiales las ven todos y solo las cambia un administrador. Las suyas aparecen solo en su lista${info.admin ? '; como administrador puede volver oficial cualquiera' : ''}.${puedeImprimir ? '' : ' Las etiquetas se imprimen desde la Estación.'}</span>
          <button class="${C.primario}" id="etd-nueva" type="button">Nueva plantilla</button></div>
        ${b ? `<div class="etd-borr"><span>Tiene un diseño sin guardar: <b>${esc(b.nombre || 'sin nombre')}</b></span><button class="etq-link" id="etd-seguir" type="button">Continuar</button><button class="etq-link" id="etd-tirar" type="button">Descartar</button></div>` : ''}
        ${grupo('Mis plantillas', info.plantillas.filter(p => !p.oficial && p.editable), 'Todavía no tiene plantillas propias: cree una nueva o duplique una oficial.')}
        ${grupo('Oficiales', info.plantillas.filter(p => p.oficial))}
        ${grupo('De otros usuarios', info.plantillas.filter(p => !p.oficial && !p.editable))}</section>`;
      const abrir = p => { if (!leerBorrador() || confirm('Hay otro diseño sin guardar y se perderá. ¿Seguir?')) { soltarBorrador(); editor(p); } };
      $('#etd-nueva').onclick = () => abrir({ id: 0, nombre: '', descripcion: '', ancho_mm: 25.4, alto_mm: 12.7, marco: false, elementos: [{ ...nuevo('texto'), texto: '{tag}', x: 1, y: 1, w: 23.4, h: 5.5, pt: 9, negrita: true, lineas: 2 }] });
      if (b) { $('#etd-seguir').onclick = () => editor(b); $('#etd-tirar').onclick = () => { soltarBorrador(); lista(); }; }
      cont.querySelectorAll('.etd-ficha').forEach(async f => {
        const p = info.plantillas.find(q => q.id === +f.dataset.id);
        f.querySelectorAll('[data-a]').forEach(bt => bt.onclick = async () => {
          const a = bt.dataset.a;
          if (a === 'editar') return abrir(copia(p));
          if (a === 'duplicar') return abrir({ ...copia(p), id: 0, nombre: p.nombre + ' (copia)', oficial: false });
          if (a === 'eliminar' && !confirm(`¿Eliminar la plantilla «${p.nombre}»?${p.oficial ? ' Es oficial: dejarán de verla todos.' : ''}`)) return;
          try {
            await json(`${A}/plantillas/${p.id}/${a === 'eliminar' ? 'eliminar' : 'oficial'}`, post(0, a === 'eliminar' ? {} : { oficial: a === 'oficial' }));
            avisar(a === 'eliminar' ? 'Plantilla eliminada.' : a === 'oficial' ? 'Ahora es oficial: la ven todos.' : 'Volvió a ser personal.');
            await alGuardar(); lista();
          } catch (e) { avisar(e.message, true); }
        });
        try { f.querySelector('img').src = URL.createObjectURL(await (await pedir(A + '/vista', post(0, { plantilla_id: 0, plantilla: p, valores: EJEMPLO }))).blob()); } catch { }
      });
    }

    function nuevo(tipo) {
      const b = { tipo, x: 1, y: 1, w: 12, h: 3, texto: null, pt: 6, pt_min: 3.5, negrita: false, alinear: 'izq', lineas: 1, rotacion: 0, grosor: 0.25 };
      return { ...b, ...({ texto: { texto: 'Texto' }, qr: { texto: '{tid} {tag}', w: 11, h: 11 }, barras: { texto: '{tid}', w: 27, h: 6 }, logo: { w: 24, h: 5.4 }, linea: { h: 0 }, rect: { h: 6 } }[tipo]) };
    }

    /* ================= Editor ================= */
    function editor(p) {
      let sel = -1, k = 10, turno = 0, reloj, tid = null, url = null, grupoAnt = null, foto = JSON.stringify(p);
      const atras = [], adelante = [];
      cont.innerHTML = `<div class="etd"><section class="${C.tarjeta} etq-c">
          <div class="etd-barra"><button class="etd-b" id="etd-volver" type="button">← Plantillas</button><span class="etd-sep"></span>
            ${Object.entries(TIPOS).map(([t, n]) => `<button class="etd-b" data-mas="${t}" type="button">+ ${n}</button>`).join('')}<span class="etd-sep"></span>
            <button class="etd-b" id="etd-des" type="button" title="Deshacer (Ctrl+Z)">↶</button><button class="etd-b" id="etd-reh" type="button" title="Rehacer (Ctrl+Y)">↷</button></div>
          <div class="etd-mesa" id="etd-mesa"><div class="etd-lienzo" id="etd-lienzo" tabindex="0"><img alt="" draggable="false"></div></div>
          <div class="${C.sub} etd-ayuda">Arrastre para mover y tire de la esquina para cambiar el tamaño (con Alt, sin ajustar a medio milímetro). Flechas: mover 0,1 mm (Mayús: 1 mm). Supr: borrar.</div>
          <div class="etq-avisos" id="etd-avisos"></div>
          <div class="etd-prueba"><label>Ver con los datos de<input id="etd-q" type="search" placeholder="Datos de ejemplo · busque un tag para probar" autocomplete="off"></label><div class="etq-lista" id="etd-res" hidden></div></div>
        </section>
        <section class="${C.tarjeta} etq-c"><h3>Plantilla</h3><div class="etd-props">
            <label class="todo">Nombre<input id="etd-nombre" maxlength="120" value="${esc(p.nombre)}"></label>
            <label class="todo">Descripción<input id="etd-desc" maxlength="300" value="${esc(p.descripcion || '')}"></label>
            <label class="todo">Tamaño de la etiqueta<select id="etd-tam">${TAMANOS.map(([, , n], i) => `<option value="${i}">${n}</option>`).join('')}<option value="">Otro tamaño</option></select></label>
            <label>Ancho (mm)<input id="etd-w" type="number" step="0.1" min="8" max="200"></label><label>Alto (mm)<input id="etd-h" type="number" step="0.1" min="5" max="110"></label>
            <label class="todo etd-chk"><input id="etd-marco" type="checkbox"> Marco alrededor de la etiqueta</label></div>
          <h3 id="etd-tit"></h3><div class="etd-props" id="etd-props"></div>
          <div class="etd-guardar"><button class="${C.primario}" id="etd-ok" type="button">Guardar</button>${puedeImprimir ? '<button class="etd-b" id="etd-usar" type="button">Guardar e imprimir</button>' : ''}</div></section></div>`;
      const lienzo = $('#etd-lienzo'), img = lienzo.querySelector('img');
      const apuntar = () => { try { localStorage.setItem(BORRADOR, foto); } catch { } };

      // Cada cambio: borrador, deshacer y nuevo dibujo. Los cambios seguidos de un mismo dato (escribir, flechas) cuentan como uno.
      function cambio(grupo = null) {
        const ahora = JSON.stringify(p);
        if (ahora !== foto) {
          if (!grupo || grupoAnt !== grupo) atras.push(foto);
          if (atras.length > 100) atras.shift();
          adelante.length = 0; foto = ahora; apuntar();
        }
        grupoAnt = grupo; pintar();
      }
      function volverA(de, a) {
        if (!de.length) return;
        const id = p.id; a.push(foto); const v = JSON.parse(de.pop());
        Object.keys(p).forEach(c => delete p[c]); Object.assign(p, v); p.id = id; foto = JSON.stringify(p); apuntar();
        sel = Math.min(sel, p.elementos.length - 1); grupoAnt = null;
        $('#etd-nombre').value = p.nombre; $('#etd-desc').value = p.descripcion || ''; medidas(); pintar(); props();
      }
      function medidas() {
        $('#etd-w').value = p.ancho_mm; $('#etd-h').value = p.alto_mm; $('#etd-marco').checked = !!p.marco;
        const i = TAMANOS.findIndex(t => Math.abs(t[0] - p.ancho_mm) < .05 && Math.abs(t[1] - p.alto_mm) < .05); $('#etd-tam').value = i < 0 ? '' : i;
      }
      const poner = (d, e) => { d.style.left = e.x * k + 'px'; d.style.top = e.y * k + 'px'; d.style.width = e.w * k + 'px'; d.style.height = e.h * k + 'px'; };
      function pintar() {
        k = Math.max(3, Math.min(26, ($('#etd-mesa').clientWidth - 48) / p.ancho_mm, 460 / p.alto_mm));
        lienzo.style.width = p.ancho_mm * k + 'px'; lienzo.style.height = p.alto_mm * k + 'px';
        lienzo.querySelectorAll('.etd-el').forEach(e => e.remove());
        p.elementos.forEach((e, i) => {
          const d = document.createElement('div'); d.className = 'etd-el' + (i === sel ? ' sel' : ''); d.dataset.i = i; d.title = TIPOS[e.tipo];
          poner(d, e); if (i === sel) d.innerHTML = '<i class="etd-tira"></i>';
          d.onpointerdown = ev => tomar(ev, i, d); lienzo.append(d);
        });
        $('#etd-des').disabled = !atras.length; $('#etd-reh').disabled = !adelante.length;
        clearTimeout(reloj); reloj = setTimeout(dibujar, 120);
      }
      async function dibujar() {
        const yo = ++turno;
        try {
          const r = await pedir(A + '/vista', post(0, { plantilla_id: 0, plantilla: p, tid, valores: tid ? null : EJEMPLO }));
          const b = await r.blob(); if (yo !== turno || !lienzo.isConnected) return;
          if (url) URL.revokeObjectURL(url);
          img.src = url = URL.createObjectURL(b); img.hidden = false;
          const av = [...new Set(decodeURIComponent(r.headers.get('X-Avisos') || '').split('\n').filter(Boolean))], letra = +r.headers.get('X-Letra-Min');
          if (letra && letra < 4) av.push(`La letra más pequeña queda en ${letra.toFixed(1)} pt: puede costar leerla.`);
          $('#etd-avisos').innerHTML = av.map(a => `<div class="${C.aviso}">${esc(a)}</div>`).join('');
        } catch (e) { if (yo === turno && lienzo.isConnected) { img.hidden = true; $('#etd-avisos').innerHTML = `<div class="${C.avisoMal}">${esc(e.message)}</div>`; } }
      }
      function elegir(i) {
        sel = i; grupoAnt = null;
        lienzo.querySelectorAll('.etd-el').forEach(d => { const s = +d.dataset.i === i; d.classList.toggle('sel', s); d.innerHTML = s ? '<i class="etd-tira"></i>' : ''; });
        props();
      }

      // Arrastrar y dimensionar.
      function tomar(ev, i, d) {
        if (ev.button) return;
        ev.preventDefault(); ev.stopPropagation(); lienzo.focus({ preventScroll: true });
        const tira = ev.target.classList.contains('etd-tira'); if (sel !== i) elegir(i);
        const e = p.elementos[i], o = { ...e }, x0 = ev.clientX, y0 = ev.clientY; let movio = false; d.setPointerCapture(ev.pointerId);
        d.onpointermove = m => {
          const px = m.clientX - x0, py = m.clientY - y0; if (!movio && Math.hypot(px, py) < 3) return; movio = true;
          const red = m.altKey ? r1 : v => r1(Math.round(v * 2) / 2), min = e.tipo === 'linea' ? 0 : 1;
          if (tira) { e.w = Math.max(min, red(o.w + px / k)); e.h = Math.max(min, red(o.h + py / k)); if (e.tipo === 'qr') e.w = e.h = Math.max(e.w, e.h); }
          else { e.x = red(o.x + px / k); e.y = red(o.y + py / k); }
          poner(d, e); medidasEl();
        };
        d.onpointerup = d.onpointercancel = () => { d.onpointermove = d.onpointerup = d.onpointercancel = null; if (movio) cambio(); };
      }
      lienzo.onpointerdown = () => elegir(-1);
      lienzo.onkeydown = ev => {
        const e = p.elementos[sel], c = ev.key.toLowerCase();
        if ((ev.ctrlKey || ev.metaKey) && (c === 'z' || c === 'y')) { ev.preventDefault(); if (c === 'y' || ev.shiftKey) volverA(adelante, atras); else volverA(atras, adelante); return; }
        if (!e) return;
        const s = ev.shiftKey ? 1 : 0.1, m = { ArrowLeft: [-s, 0], ArrowRight: [s, 0], ArrowUp: [0, -s], ArrowDown: [0, s] }[ev.key];
        if (m) { ev.preventDefault(); e.x = r1(e.x + m[0]); e.y = r1(e.y + m[1]); cambio('flechas'); medidasEl(); }
        else if (ev.key === 'Delete') { ev.preventDefault(); borrar(); }
      };
      const borrar = () => { p.elementos.splice(sel, 1); sel = -1; cambio(); props(); };
      function medidasEl() { const e = p.elementos[sel]; if (e) ['x', 'y', 'w', 'h'].forEach(c => { const n = $(`#etd-props [data-c=${c}]`); if (n && n !== document.activeElement) n.value = r1(e[c]); }); }

      // Propiedades del elemento elegido.
      function props() {
        const e = p.elementos[sel], c = $('#etd-props'); $('#etd-tit').textContent = e ? TIPOS[e.tipo] : 'Elemento';
        if (!e) { c.innerHTML = `<div class="${C.sub} todo">Haga clic en un elemento de la etiqueta para cambiarlo, o agregue uno desde la barra.</div>`; return; }
        const num = (cl, n, s = 0.1, min = '') => `<label>${n}<input type="number" step="${s}" min="${min}" data-c="${cl}" value="${Math.round(e[cl] * 100) / 100}"></label>`;
        const ops = (l, v) => l.map(([a, n]) => `<option value="${esc(a)}" ${String(a) === String(v) ? 'selected' : ''}>${esc(n)}</option>`).join('');
        const conCod = ['qr', 'barras'].includes(e.tipo), conTexto = conCod || e.tipo === 'texto';
        c.innerHTML = `${conCod ? `<label class="todo">Qué guarda el código<select id="etd-cod">${ops(CODIGOS, e.texto)}<option value="" ${CODIGOS.some(q => q[0] === e.texto) ? '' : 'selected'}>Personalizado</option></select></label>` : ''}
          ${conTexto ? `<label class="todo">${conCod ? 'Contenido' : 'Texto'}<textarea data-c="texto" rows="2" maxlength="500">${esc(e.texto || '')}</textarea></label>
          <label class="todo">Insertar un dato del tag<select id="etd-campo"><option value="">Elija…</option>${ops([...Object.entries(CAMPOS), ['hoy', 'Fecha de hoy']])}</select></label>` : ''}
          ${e.tipo === 'texto' ? `${num('pt', 'Letra (pt)', 0.5, 2)}${num('pt_min', 'Achicar hasta (pt)', 0.5, 2)}${num('lineas', 'Renglones, máximo', 1, 1)}
          <label>Alineación<select data-c="alinear">${ops([['izq', 'Izquierda'], ['centro', 'Centro'], ['der', 'Derecha']], e.alinear)}</select></label><label class="todo etd-chk"><input type="checkbox" data-c="negrita" ${e.negrita ? 'checked' : ''}> Negrita</label>` : ''}
          ${['linea', 'rect'].includes(e.tipo) ? num('grosor', 'Grosor (mm)', 0.05, 0.1) : ''}
          ${['texto', 'barras', 'logo'].includes(e.tipo) ? `<label>Giro<select data-c="rotacion">${ops([[0, 'Sin girar'], [90, '90° a la derecha'], [270, '90° a la izquierda']], e.rotacion)}</select></label>` : ''}
          <div class="todo etd-medidas">${num('x', 'Izquierda')}${num('y', 'Arriba')}${num('w', 'Ancho', 0.1, 0)}${num('h', 'Alto', 0.1, 0)}</div>
          <div class="todo etd-acc"><button class="etq-link" data-e="centrar" type="button">Centrar a lo ancho</button>${e.tipo === 'qr' ? '' : '<button class="etq-link" data-e="ancho" type="button">Usar todo el ancho</button>'}<button class="etq-link" data-e="duplicar" type="button">Duplicar</button><button class="etq-link etq-err" data-e="borrar" type="button">Borrar</button></div>`;
        c.querySelectorAll('[data-c]').forEach(i => i.oninput = () => {
          const cl = i.dataset.c;
          if (i.type === 'checkbox') e[cl] = i.checked;
          else if (i.type === 'number') { if (i.value === '' || !Number.isFinite(+i.value)) return; e[cl] = cl === 'lineas' ? Math.max(1, Math.round(+i.value)) : +i.value; }
          else if (cl === 'rotacion') { const g = +i.value; if (!e.rotacion !== !g) [e.w, e.h] = [e.h, e.w]; e.rotacion = g; medidasEl(); }
          else e[cl] = i.value;
          cambio(sel + cl);
        });
        const texto = c.querySelector('textarea'), cod = $('#etd-cod'), campo = $('#etd-campo');
        if (cod) cod.onchange = () => { if (cod.value) { e.texto = texto.value = cod.value; cambio(); } };
        if (campo) campo.onchange = () => {
          if (!campo.value) return;
          texto.setRangeText(`{${campo.value}}`, texto.selectionStart, texto.selectionEnd, 'end');
          e.texto = texto.value; campo.value = ''; cambio(); texto.focus();
        };
        c.querySelectorAll('[data-e]').forEach(b => b.onclick = () => {
          const a = b.dataset.e;
          if (a === 'borrar') return borrar();
          if (a === 'centrar') e.x = r1((p.ancho_mm - e.w) / 2);
          if (a === 'ancho') { e.x = 1; e.w = r1(p.ancho_mm - 2); }
          if (a === 'duplicar') { p.elementos.push({ ...e, x: r1(e.x + 1), y: r1(e.y + 1) }); sel = p.elementos.length - 1; }
          cambio(); props();
        });
      }

      cont.querySelectorAll('[data-mas]').forEach(b => b.onclick = () => {
        const t = b.dataset.mas;
        if (t === 'logo' && (p.ancho_mm < info.logo.ancho || p.alto_mm < info.logo.alto)) return avisar(`El logo no cabe en esta etiqueta: necesita al menos ${info.logo.ancho} × ${info.logo.alto} mm.`, true);
        const e = nuevo(t);
        e.w = Math.min(e.w, r1(p.ancho_mm - 1.4)); e.h = Math.min(e.h, r1(p.alto_mm - 1.4)); if (t === 'qr') e.w = e.h = Math.min(e.w, e.h);
        e.x = r1((p.ancho_mm - e.w) / 2); e.y = r1((p.alto_mm - e.h) / 2);
        p.elementos.push(e); sel = p.elementos.length - 1; cambio(); props(); lienzo.focus({ preventScroll: true });
      });
      $('#etd-des').onclick = () => volverA(atras, adelante); $('#etd-reh').onclick = () => volverA(adelante, atras);
      $('#etd-nombre').oninput = ev => { p.nombre = ev.target.value; cambio('nombre'); };
      $('#etd-desc').oninput = ev => { p.descripcion = ev.target.value; cambio('desc'); };
      $('#etd-marco').onchange = ev => { p.marco = ev.target.checked; cambio(); };
      $('#etd-tam').onchange = ev => { if (ev.target.value === '') return; [p.ancho_mm, p.alto_mm] = TAMANOS[+ev.target.value]; medidas(); cambio(); };
      $('#etd-w').onchange = $('#etd-h').onchange = () => { const w = +$('#etd-w').value, h = +$('#etd-h').value; if (w > 0 && h > 0) { p.ancho_mm = w; p.alto_mm = h; medidas(); cambio(); } };
      let h; $('#etd-q').oninput = ev => {
        clearTimeout(h); h = setTimeout(async () => {
          const q = ev.target.value.trim(), r = $('#etd-res'); if (!r) return;
          if (!q && tid) { tid = null; dibujar(); }
          if (q.length < 2) { r.hidden = true; return; }
          try {
            const l = await json(A + '/tags?' + new URLSearchParams({ q, limite: 15 })); r.hidden = false;
            r.innerHTML = l.map(t => `<button type="button" data-tid="${esc(t.tid)}"><span><b>${esc(t.tag)}</b><span class="${C.sub}">${esc(t.tid)}</span></span></button>`).join('') || `<div class="${C.sub}" style="padding:8px">Sin resultados.</div>`;
            r.querySelectorAll('[data-tid]').forEach(b => b.onclick = () => { tid = b.dataset.tid; $('#etd-q').value = b.querySelector('b').textContent; r.hidden = true; dibujar(); });
          } catch (e) { avisar(e.message, true); }
        }, 200);
      };

      async function guardar() {
        if (!p.nombre.trim()) { $('#etd-nombre').focus(); avisar('Póngale nombre a la plantilla.', true); return null; }
        if (p.id && p.oficial && !confirm(`«${p.nombre}» es oficial: el cambio lo verán todos. ¿Guardar?`)) return null;
        const bs = [$('#etd-ok'), $('#etd-usar')].filter(Boolean); bs.forEach(b => b.disabled = true);
        try {
          const r = await json(A + '/plantillas', post(0, p)); p.id = r.id; foto = JSON.stringify(p); soltarBorrador();
          await alGuardar(); avisar('Plantilla guardada.'); return r.id;
        } catch (e) { avisar(e.message, true); return null; }
        finally { bs.forEach(b => b.disabled = false); }
      }
      $('#etd-ok').onclick = guardar;
      if (puedeImprimir) $('#etd-usar').onclick = async () => { const id = await guardar(); if (id) usar(id); };
      $('#etd-volver').onclick = () => lista();   // lo no guardado queda como borrador
      medidas(); pintar(); props();
      let ancho = $('#etd-mesa').clientWidth;
      const ro = new ResizeObserver(() => { if (!lienzo.isConnected) return ro.disconnect(); const a = $('#etd-mesa').clientWidth; if (a !== ancho) { ancho = a; requestAnimationFrame(pintar); } }); ro.observe($('#etd-mesa'));
    }
  }

  window.EtiquetadoraDisenador = { montar };
})();
