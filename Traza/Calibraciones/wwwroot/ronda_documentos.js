/* TRAZA · Documentos de la ronda (15-12-2026): los mismos botones y la misma ventana de correo en /ct (temperatura) y /cp (presión).
   El informe general de la ronda es UNO solo, con temperatura y presión; la carpeta de la ronda (SharePoint y .zip) trae los dos.
   Uso: DocumentosRonda.montar(elemento, rondaId)  · usa dialogo, api, toast, esc, fdObj y $ de la página (iguales en los dos módulos). */
window.DocumentosRonda = (function () {
  'use strict';
  // Destinatario que el correo trae ya escrito en «Para» (la Unidad de Automatización); se puede cambiar o agregar otros con «;».
  const PARA_DEFECTO = 'IPE_Automatizacion@Coopelesca.co.cr';
  // Descarga con el nombre que da el servidor (el PDF o el .zip se arman con Edge sin ventana: salen limpios y con colores).
  const bajar = (ruta, defecto, espera) => async ev => {
    const b = ev.currentTarget, txt = b.innerHTML;
    b.disabled = true; b.innerHTML = `<span aria-hidden="true">⏳</span> ${espera}`;
    try {
      const resp = await fetch(ruta);
      if (!resp.ok) { let m = ''; try { m = (await resp.json()).error; } catch { } throw new Error(m || 'Error ' + resp.status); }
      const cd = resp.headers.get('Content-Disposition') || '';
      const nombre = decodeURIComponent(cd.match(/filename\*=UTF-8''([^;]+)/)?.[1] || cd.match(/filename="?([^";]+)"?/)?.[1] || defecto);
      const url = URL.createObjectURL(await resp.blob());
      const a = document.createElement('a'); a.href = url; a.download = nombre; document.body.appendChild(a); a.click(); a.remove();
      setTimeout(() => URL.revokeObjectURL(url), 30000);
      toast(`Descargado: ${nombre}`);
    } catch (e) { toast(e.message, true); }
    finally { b.disabled = false; b.innerHTML = txt; }
  };

  async function montar(cont, id) {
    if (!cont) return;
    let d;
    try { d = await api(`api/rondas/${id}/documentos`); } catch { cont.innerHTML = ''; return; }
    const mags = (d.magnitudes || []).map(m => m.toLowerCase()).join(' y ');
    cont.innerHTML = `
      <button type="button" class="btn-informe" data-a="correo" title="Un solo correo con la ronda completa (${esc(mags)}): con enlaces a SharePoint o con el PDF y el .zip adjuntos"><span aria-hidden="true">✉</span> Enviar por correo</button>
      ${d.sharepoint ? `<button type="button" class="btn-informe" data-a="sp" title="La carpeta de la ronda en SharePoint › DIPE › TRAZA › Verificaciones: el informe general y el PDF y el Excel de cada prueba aprobada (${esc(mags)}). Se guarda sola al aprobar; este botón la pone al día ahora y la abre."><span aria-hidden="true">☁</span> Guardar en SharePoint</button>` : ''}
      <button type="button" class="btn-informe" data-a="zip" title="Una carpeta (.zip) con el informe general y, por magnitud, el PDF y el Excel de cada prueba aprobada"><span aria-hidden="true">⬇</span> Descargar todo (.zip)</button>
      <button type="button" class="primario" data-a="pdf" title="El informe general de la ronda (${esc(mags)}) en un solo PDF, firmado por usted">Descargar informe (PDF)</button>`;
    const btn = a => cont.querySelector(`[data-a="${a}"]`);
    btn('pdf').onclick = bajar(`api/rondas/${id}/informe.pdf`, d.informe, 'Preparando PDF…');
    btn('zip').onclick = bajar(`api/rondas/${id}/descargar`, d.zip, 'Preparando .zip…');
    btn('correo').onclick = () => abrirCorreo(id);
    if (d.sharepoint) btn('sp').onclick = async ev => {
      const b = ev.currentTarget, txt = b.innerHTML;
      b.disabled = true; b.innerHTML = '<span aria-hidden="true">⏳</span> Guardando y subiendo…';
      try {
        const j = await api(`api/rondas/${id}/sharepoint`, { json: {} });
        if (!j.subido) { toast('Los documentos se guardaron, pero OneDrive todavía los está subiendo. Abra la carpeta en SharePoint en un momento (o vuelva a pulsar este botón).', true); return; }
        toast(j.archivos || j.retirados ? `Listo en SharePoint: ${j.archivos} archivo(s) nuevos o actualizados${j.retirados ? `, ${j.retirados} pasado(s) a «Retirados»` : ''}.` : 'SharePoint ya tenía todos los documentos de la ronda al día.');
        if (j.carpeta) window.open(j.carpeta, '_blank', 'noopener');
      } catch (e) { toast(e.message, true); }
      finally { b.disabled = false; b.innerHTML = txt; }
    };
  }

  /* ---------- Ventana «Enviar informe por correo» (tipo Outlook), con la vista previa del correo tal como llegará ---------- */
  async function abrirCorreo(id) {
    let v;
    try { v = await api(`api/rondas/${id}/correo/vista`); } catch (e) { toast(e.message, true); return; }
    if (!v.local) { toast('«Enviar por correo» usa el Outlook de la PC donde corre TRAZA: solo funciona desde esa PC.', true); return; }
    const [nPdf, nZip] = v.adjuntos;
    // Para usa la «Información guardada» del navegador; CC sugiere las direcciones usadas antes en TRAZA (guardadas en este navegador).
    const RECIENTES = 'traza.correo.recientes';
    const recientes = (() => { try { return JSON.parse(localStorage.getItem(RECIENTES)) || []; } catch { return []; } })();
    const f = dialogo('Nuevo correo · Informe general de ronda', `
      <div class="correo">
        <div class="correo-campos">
          <div class="correo-fila"><span>Para</span><input name="para" type="text" autocomplete="email" list="correoPara" value="${esc(PARA_DEFECTO)}" placeholder="correo@coopelesca.co.cr; otro@coopelesca.co.cr">
            <datalist id="correoPara">${[...new Set([PARA_DEFECTO, ...recientes])].map(x => `<option value="${esc(x)}">`).join('')}</datalist></div>
          <div class="correo-fila"><span>CC</span><input name="cc" type="text" autocomplete="off" list="correoRecientes" placeholder="(opcional)">
            <datalist id="correoRecientes">${recientes.map(x => `<option value="${esc(x)}">`).join('')}</datalist></div>
          <div class="correo-fila"><span>Asunto</span><input name="asunto" type="text" maxlength="250" value="${esc(v.asunto)}"></div>
          ${v.sharepoint ? `<div class="correo-fila correo-adjs"><span>Documentos</span><div>
            <label class="correo-ficha"><input type="radio" name="modo" value="enlaces" checked><b>🔗 Enlaces a SharePoint</b> <span class="sub">(recomendado: una sola copia en DIPE › TRAZA)</span></label>
            <label class="correo-ficha"><input type="radio" name="modo" value="adjuntos"><b>📎 Adjuntar archivos</b></label></div></div>` : ''}
          <div class="correo-fila correo-adjs" id="filaAdjuntos"${v.enlaces ? ' style="display:none"' : ''}><span>Adjuntos</span><div>
            <label class="correo-ficha"><input type="checkbox" name="pdf" checked><b>📄 ${esc(nPdf)}</b></label>
            <label class="correo-ficha"><input type="checkbox" name="zip" checked><b>🗂 ${esc(nZip)}</b></label></div></div>
        </div>
        <div class="correo-barra" role="toolbar" aria-label="Formato del mensaje">
          <button type="button" data-c="bold" title="Negrita (Ctrl+B)"><b>N</b></button>
          <button type="button" data-c="italic" title="Cursiva (Ctrl+I)"><i>K</i></button>
          <button type="button" data-c="underline" title="Subrayado (Ctrl+U)"><u>S</u></button>
          <span class="sep"></span>
          <button type="button" data-c="insertUnorderedList" title="Lista con viñetas">• Lista</button>
          <button type="button" data-c="insertOrderedList" title="Lista numerada">1. Lista</button>
          <span class="sep"></span>
          <button type="button" data-c="removeFormat" title="Quitar formato">Quitar formato</button>
          <span class="correo-nota">Escriba en el recuadro punteado; el resto del correo lo arma TRAZA.</span>
        </div>
        <div class="correo-hoja"></div>
        <p class="sub">El correo lleva la ronda completa (temperatura y presión). Se envía desde su cuenta con Outlook, sin abrirlo, y queda en sus Elementos enviados. Separe varias direcciones con «;». Sin destinatarios puede abrirlo como borrador en Outlook.</p>
      </div>`, { ok: 'Enviar', ancho: 'min(860px, 96vw)', alGuardar: async fd => {
        const o = fdObj(fd);
        if (!o.para) throw new Error('Escriba al menos un destinatario en «Para».');
        if (!enlaces() && !fd.get('pdf') && !fd.get('zip')) throw new Error('Elija al menos un adjunto.');
        const b = f.querySelector('button[value="ok"]'); b.disabled = true; b.textContent = enlaces() ? 'Guardando en SharePoint y enviando…' : 'Enviando… (unos segundos)';
        try {
          const j = await api(`api/rondas/${id}/correo`, { json: { para: o.para, cc: o.cc, asunto: o.asunto, mensaje_html: editor.innerHTML, pdf: !!fd.get('pdf'), zip: !!fd.get('zip'), enlaces: enlaces() } });
          try { localStorage.setItem(RECIENTES, JSON.stringify([...new Set([...j.para, ...(j.cc || []), ...recientes].map(x => x.toLowerCase()))].slice(0, 25))); } catch { }
          toast((j.salio === false ? 'Correo listo: quedó en la Bandeja de salida de Outlook y saldrá en cuanto Outlook se conecte.' : `Correo enviado a ${j.para.join(', ')}${j.cc?.length ? ' (CC ' + j.cc.join(', ') + ')' : ''}.`) + (j.subido === false ? ' Aviso: OneDrive todavía estaba subiendo los documentos; los enlaces funcionarán en cuanto termine.' : ''));
        } finally { b.disabled = false; b.textContent = 'Enviar'; }
      } });
    // El correo se dibuja entero (la plantilla tiene tablas abiertas antes del mensaje): el editor va en el lugar del mensaje.
    let editor;
    const pintar = (x, msg) => { f.querySelector('.correo-hoja').innerHTML = x.antes + '<div class="correo-editor" contenteditable="true" spellcheck="true" lang="es"></div>' + x.despues; editor = f.querySelector('.correo-editor'); editor.innerHTML = msg; };
    pintar(v, v.mensaje);
    const enlaces = () => !!f.querySelector('[name="modo"][value="enlaces"]')?.checked;
    // Al cambiar entre enlaces y adjuntos, o quitar/poner un adjunto, la vista previa se actualiza. El mensaje escrito se conserva;
    // si todavía es el mensaje por defecto, se cambia por el del otro modo.
    let modoAnt = v.enlaces ? 'enlaces' : 'adjuntos';
    const repintar = async () => {
      try {
        const modo = enlaces() ? 'enlaces' : 'adjuntos';
        f.querySelector('#filaAdjuntos').style.display = modo === 'enlaces' ? 'none' : '';
        const x = await api(`api/rondas/${id}/correo/vista?pdf=${f.pdf.checked}&zip=${f.zip.checked}&enlaces=${modo === 'enlaces'}`);
        const limpio = s => s.replace(/\s+/g, ' ').trim();
        const m = limpio(editor.innerHTML) === limpio(v.mensajes ? v.mensajes[modoAnt] : '') ? x.mensaje : editor.innerHTML;
        pintar(x, m); modoAnt = modo;
      } catch { }
    };
    f.querySelectorAll('[name="pdf"],[name="zip"],[name="modo"]').forEach(c => c.onchange = repintar);
    f.querySelectorAll('.correo-barra button[data-c]').forEach(btn => {
      btn.onmousedown = ev => ev.preventDefault();   // no quitar el foco ni la selección del editor
      btn.onclick = () => { editor.focus(); document.execCommand(btn.dataset.c, false, null); };
    });
    // Botón extra: abrir como borrador en Outlook (sin destinatarios).
    const acc = f.querySelector('.acciones');
    const bb = document.createElement('button'); bb.type = 'button'; bb.textContent = 'Abrir en Outlook'; bb.title = 'Abre este correo como borrador en Outlook, con los adjuntos';
    bb.onclick = async () => {
      bb.disabled = true; bb.textContent = 'Abriendo…';
      try { await api(`api/rondas/${id}/correo`, { json: { asunto: f.asunto.value, mensaje_html: editor.innerHTML, pdf: f.pdf.checked, zip: f.zip.checked, enlaces: enlaces() } }); $('#dlg').close(); toast('Borrador abierto en Outlook.'); }
      catch (e) { $('#dlgErr').textContent = e.message; } finally { bb.disabled = false; bb.textContent = 'Abrir en Outlook'; }
    };
    acc.insertBefore(bb, acc.firstChild);
    f.querySelector('[name="cc"]').focus();   // «Para» ya viene con la Unidad de Automatización
  }

  return { montar, abrirCorreo };
})();
