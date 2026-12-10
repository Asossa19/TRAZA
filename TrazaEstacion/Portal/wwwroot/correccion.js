/* TRAZA Estación · corregir una prueba de temperatura ya enviada. Fase 5, etapa R3b (2026-12-09).
   Igual que en la Estación anterior (GestorCT\Estacion\wwwroot\preparar.js, #/preparar/corregir/ID, desde el 28-11-2026):
     - se corrige el tag (la prueba toma el sensor instalado en ese tag), los datos del sensor (también en el catálogo de Gestor CT),
       la ficha y las observaciones del informe; las fotos de la prueba no se quitan (son evidencia), solo se agregan;
     - lo medido no cambia: TRAZA guarda una revisión nueva con su motivo (si la prueba ya está aprobada, la corrección espera al ingeniero);
     - si el tag correcto ya tiene una prueba en la ronda, se elige entre intercambiarlas o dejar las dos;
     - no toca el pozo: se puede corregir con una prueba en curso.
   Va por el puente /api/ct (POST pruebas/<id>/corregir); el registro de esta PC no cambia (su huella es la de lo que se envió). */
'use strict';
const REVISION_T = [['vaina', 'Vaina / funda', 'Sin golpes, dobleces ni corrosión'], ['cabezal', 'Cabezal y borneras', 'Tapa, borneras y prensaestopas en buen estado'], ['cable', 'Cable y conexión', 'Aislamiento sin cortes; conexión firme']];

async function vTempCorregir(v, id) {
  const d = await ct('pruebas/' + enc(id)), p = d.prueba;
  if (p.estado === 'rechazada') throw new Error('Esta prueba fue rechazada por el ingeniero: no se corrige, hay que repetirla.');
  if ((d.correcciones || []).some(k => k.estado === 'pendiente')) throw new Error('Esta prueba ya tiene una corrección esperando la aprobación del ingeniero.');
  let f0 = {}; try { f0 = JSON.parse(p.ficha_json || '{}') || {}; } catch { f0 = {}; }
  const st = { central: p.central || '', tid: p.tid || null, tagNombre: p.tag_nombre, sensor: null, tags: [] };
  const [centrales] = await Promise.all([ct('centrales'), (async () => { st.tags = st.central ? await ct('tags?central=' + enc(st.central)) : []; })(),
    (async () => { st.sensor = (await ct('sensores/' + p.sensor_id)).sensor; })()]);
  const fotos = [];   // fotos nuevas (las de la prueba se quedan)
  const fx = f0.fotos || [];
  const rev0 = f0.revision || {};
  v.innerHTML = `<div class="panel"><div class="cabecera"><div><h2>Corregir prueba · ${esc(p.tag_nombre || 'prueba libre')} ${chipRevIng(p)}${p.rev > 0 ? ' ' + chip('info', 'Rev. ' + p.rev) : ''}</h2>
        <div class="sub">${esc(p.central || '')} · ${fFecha(p.inicio)} · ${esc(TIPO_T[p.tipo] || p.tipo)} · ${chipRes(p.resultado)}</div></div>
      <div class="fila"><a class="boton" href="#/prueba/${enc(id)}">← La prueba</a><a class="boton" href="#/pruebas">Mis pruebas</a></div></div>
      <div class="aviso"><b>No se mide de nuevo:</b> lo medido queda igual. Se corrigen el tag, los datos del sensor y la ficha, y TRAZA guarda una revisión nueva con su motivo.
        ${p.estado === 'aprobada' ? '<br>Como ya está <b>aprobada</b>, la corrección necesita la aprobación del ingeniero; mientras tanto sigue vigente la versión aprobada.' : ''}</div></div>
    <form id="fCorr" novalidate>
      <div class="panel"><h3 style="margin-top:0">0. Tag de la prueba</h3>
        <div class="campos-t"><label>Central<select id="crCentral" style="min-width:140px">${centrales.map(c => `<option ${c.central === st.central ? 'selected' : ''}>${esc(c.central)}</option>`).join('')}</select></label>
          <label style="flex:1;min-width:300px">Tag correcto<select id="crTag"></select></label></div>
        <div class="sub" id="crTagNota"></div></div>
      <div class="rejilla-temp">
        <div class="panel"><h3 style="margin-top:0">1. Datos técnicos del sensor</h3>
          <div class="sub" style="margin-bottom:8px">Si corrige un dato del sensor, se corrige también en el <b>catálogo</b> (afecta las pruebas futuras de este sensor).
            La clase de aquí es la que se usa para evaluar la prueba (NA = clase C).</div>
          <div id="crSensor"></div></div>
        <div class="panel"><h3 style="margin-top:0">2. Inspección del sensor</h3>
          <div class="sub">Fotos de la prueba (no se pueden quitar: son evidencia)</div>
          <div class="fotos">${fx.map(x => `<figure><a href="/api/ct/pruebas/${enc(id)}/fotos/${x.n}" target="_blank" rel="noopener"><img src="/api/ct/pruebas/${enc(id)}/fotos/${x.n}" alt="Foto ${x.n} de la prueba"></a></figure>`).join('') || '<div class="sub">La prueba no tiene fotos.</div>'}</div>
          <div class="sub" style="margin-top:8px">Fotos nuevas (hasta 3)</div>
          <div class="fotos" id="crFotos"></div>
          <div class="fila" style="margin-top:6px"><input type="file" id="crArch" accept="image/*" multiple hidden><button type="button" id="crBArch">Agregar foto…</button><button type="button" id="crBCam">📷 Tomar con la cámara</button></div>
          <h3>Revisión visual</h3>
          <table class="revision"><tbody>${REVISION_T.map(([k, n, ay]) => `<tr><td><b>${n}</b><div class="sub">${ay}</div></td>${[['bien', 'Bien'], ['danado', 'Con daño'], ['na', 'No aplica']]
            .map(([vv, t]) => `<td><label class="opcion"><input type="radio" name="rev_${k}" value="${vv}" ${rev0[k] === vv ? 'checked' : ''}> ${t}</label></td>`).join('')}</tr>`).join('')}</tbody></table>
          <label>Observaciones del sensor *</label>
          <textarea name="obs" maxlength="2000">${esc(f0.observaciones || '')}</textarea>
          <div class="pregunta"><b>¿Se cambió el sensor o es el mismo que tenía el tag?</b>
            <div class="fila"><label class="opcion"><input type="radio" name="cambio" value="mismo" ${f0.sensor_cambiado === false ? 'checked' : ''}> Es el mismo sensor</label>
              <label class="opcion"><input type="radio" name="cambio" value="cambiado" ${f0.sensor_cambiado === true ? 'checked' : ''}> Se cambió por otro</label></div></div>
        </div>
      </div>
      <div class="panel"><h3 style="margin-top:0">3. Informe y motivo</h3>
        <label>Observaciones del técnico (las del informe)</label><textarea name="notasInf" maxlength="2000">${esc(p.notas || '')}</textarea>
        <label>Motivo de la corrección *</label><textarea name="motivoCorr" maxlength="1000" placeholder="Ej.: se confundieron los sensores de METAL y ACEITE al asignar la prueba; la clase real del sensor es C…"></textarea>
        <div class="aviso" id="crFalta" style="margin-top:10px"></div><div class="msg-error" id="crErr"></div>
        <div class="acciones"><a class="boton" href="#/prueba/${enc(id)}">Cancelar</a><button class="primario" id="crEnviar">Enviar corrección</button></div></div>
    </form>`;
  const f = $('#fCorr');

  // Tag: la lista de la central; si se elige otro tag, la prueba toma el sensor instalado en ese tag (lo mismo que hará TRAZA).
  const pintarTags = () => {
    $('#crTag').innerHTML = (st.tags.some(x => x.tid === st.tid) ? '' : '<option value="">— Elija el tag —</option>')
      + st.tags.map(x => `<option value="${esc(x.tid)}" ${x.tid === st.tid ? 'selected' : ''}>${esc(x.tag)} · ${esc(x.descripcion || '')}</option>`).join('');
    $('#crTagNota').innerHTML = `${st.tid !== (p.tid || null) ? `<b>Antes: ${esc(p.tag_nombre || 'sin tag')}.</b> ` : ''}Si elige otro tag, la prueba toma el sensor instalado en ese tag. Si ese tag ya tiene una prueba en la ronda, se le preguntará si intercambiarlas.`;
  };
  // Datos del sensor: se repintan al cambiar de tag (otro sensor). Las confirmaciones se recuerdan de la ficha original solo para el sensor original.
  const pintarSensor = () => {
    const s = st.sensor, orig = s?.id === p.sensor_id, fija = serieValida(s?.serie);
    $('#crSensor').innerHTML = s ? `<dl class="datos" style="margin-bottom:8px"><dt>Sensor</dt><dd>${esc(nombreSensor(s))} · n.º ${s.id}${orig ? '' : ' ' + chip('aviso', 'otro sensor')}</dd></dl>
      ${camposSensorHtml(s, { serieFija: fija })}
      ${fija ? `<label class="opcion"><input type="checkbox" name="serieOk" ${orig && f0.serie_confirmada ? 'checked' : ''}> Verifiqué en el sensor físico que su serie es <code>${esc(s.serie)}</code></label>`
        : '<div class="sub">Este sensor no tiene serie registrada (es opcional). Si la encuentra, escríbala arriba.</div>'}
      <label class="opcion"><input type="checkbox" name="dimOk" ${orig && f0.dimensiones_confirmadas ? 'checked' : ''}> Las dimensiones de arriba corresponden al sensor</label>`
      : '<div class="aviso mal">Elija el tag correcto.</div>';
    if (s) reglasRtd(f);
  };
  const leer = () => ({ obs: f.obs.value, notas: f.notasInf.value, motivo: f.motivoCorr.value, cambio: f.querySelector('[name=cambio]:checked')?.value || '',
    serieOk: f.serieOk ? f.serieOk.checked : null, dimOk: !!f.dimOk?.checked, rev: Object.fromEntries(REVISION_T.map(([k]) => [k, f.querySelector(`[name=rev_${k}]:checked`)?.value || ''])) });
  const faltan = () => {
    const x = leer(), l = [];
    if (!st.tid) l.push('elegir el tag correcto');
    if (st.sensor) {
      const o = leerCamposSensor(f);
      if (o.tipo !== 'RTD') l.push('tipo RTD');
      else if (o.r0 == null || o.hilos == null || !o.clase) l.push('R0, hilos y clase IEC 60751');
    }
    if (!x.cambio) l.push('responder si se cambió el sensor');
    if (x.serieOk === false) l.push('confirmar la serie del sensor físico');
    if (st.sensor && !x.dimOk) l.push('confirmar las dimensiones');
    if (!fx.length && !fotos.length) l.push('al menos una foto del sensor');
    const sinRev = REVISION_T.filter(([k]) => !x.rev[k]).map(([k]) => k); if (sinRev.length) l.push('revisión visual: ' + sinRev.join(', '));
    if (x.obs.trim().length < 3) l.push('observaciones del sensor');
    else if (Object.values(x.rev).includes('danado') && x.obs.trim().length < 10) l.push('describir el daño en las observaciones');
    if (x.motivo.trim().length < 5) l.push('el motivo de la corrección (al menos 5 letras)');
    return l;
  };
  const actualizar = () => {
    const l = faltan(); $('#crFalta').innerHTML = l.length ? `<b>Falta para enviar la corrección (${l.length}):</b> ${l.map(esc).join(' · ')}` : '<b>✔ Lista para enviar.</b>';
    $('#crFalta').className = 'aviso ' + (l.length ? '' : 'ok'); $('#crEnviar').disabled = !!l.length;
  };
  const pintarFotos = () => {
    $('#crFotos').innerHTML = fotos.map((u, i) => `<figure><img src="${u}" alt="Foto nueva ${i + 1}"><button type="button" class="chico" data-i="${i}" title="Quitar la foto">✕</button></figure>`).join('') || '<div class="sub">Ninguna.</div>';
    $('#crBArch').disabled = $('#crBCam').disabled = fotos.length >= 3; actualizar();
  };
  $('#crFotos').onclick = e => { const b = e.target.closest('button'); if (b) { fotos.splice(+b.dataset.i, 1); pintarFotos(); } };
  $('#crBArch').onclick = () => $('#crArch').click();
  $('#crArch').onchange = async e => { for (const a of e.target.files) { if (fotos.length >= 3) { toast('Máximo 3 fotos nuevas.', true); break; } try { fotos.push(await reducirFoto(a)); } catch { toast('No se pudo leer la imagen.', true); } } e.target.value = ''; pintarFotos(); };
  $('#crBCam').onclick = async () => { try { fotos.push(await camaraFoto()); pintarFotos(); } catch (e) { if (e.message !== 'cancelada') toast(e.message, true); } };
  $('#crCentral').onchange = async e => {
    st.central = e.target.value;
    try { st.tags = await ct('tags?central=' + enc(st.central)); } catch (er) { toast(er.message, true); st.tags = []; }
    if (!st.tags.some(x => x.tid === st.tid)) { st.tid = null; st.sensor = null; pintarSensor(); }
    pintarTags(); actualizar();
  };
  $('#crTag').onchange = async e => {
    const tid = e.target.value || null;
    try {
      if (!tid) { st.tid = null; st.sensor = null; }
      else if (tid === p.tid) { st.tid = tid; st.sensor = (await ct('sensores/' + p.sensor_id)).sensor; }
      else {
        const dt = await ct('tags/' + enc(tid)), act = dt.instalaciones.find(i => !i.hasta);
        if (!act) { toast(`El tag ${dt.tag.tag} no tiene un sensor instalado: regístrelo primero en la ficha del tag.`, true); e.target.value = st.tid || ''; return; }
        st.tid = tid; st.sensor = (await ct('sensores/' + act.sensor_id)).sensor;
      }
    } catch (er) { toast(er.message, true); return; }
    pintarSensor(); pintarTags(); actualizar();
  };
  f.oninput = f.onchange = actualizar;
  pintarTags(); pintarSensor(); pintarFotos();

  f.onsubmit = async ev => {
    ev.preventDefault(); $('#crErr').textContent = '';
    if (faltan().length) return;
    const b = $('#crEnviar'); b.disabled = true; b.textContent = 'Enviando…';
    try {
      const x = leer(), cuerpo = { motivo: x.motivo.trim() };
      // 1) Datos del sensor corregidos: se actualizan en el catálogo y la prueba toma esa versión (y su clase).
      const o = leerCamposSensor(f), s = st.sensor;
      if (sensorCambio(o, s)) { const r = await ct('sensores/' + s.id, { method: 'PUT', json: { ...s, ...o } }); st.sensor = r.sensor || r; cuerpo.actualizar_sensor = true; }
      // 2) Tag, observaciones del informe y ficha: solo lo que cambió.
      if (st.tid !== (p.tid || null)) cuerpo.tid = st.tid;
      if (x.notas.trim() !== (p.notas || '')) cuerpo.notas = x.notas.trim();
      const fi = {}, rev = {};
      if (x.obs.trim() !== (f0.observaciones || '')) fi.observaciones = x.obs.trim();
      for (const [k] of REVISION_T) if (x.rev[k] && x.rev[k] !== rev0[k]) rev[k] = x.rev[k];
      if (Object.keys(rev).length) fi.revision = rev;
      if (x.serieOk != null && x.serieOk !== !!f0.serie_confirmada) fi.serie_confirmada = x.serieOk;
      if (x.dimOk !== !!f0.dimensiones_confirmadas) fi.dimensiones_confirmadas = x.dimOk;
      const sc = x.cambio === 'cambiado'; if (sc !== f0.sensor_cambiado) fi.sensor_cambiado = sc;
      if (Object.keys(fi).length) cuerpo.ficha = fi;
      if (fotos.length) cuerpo.fotos = fotos.map(u => ({ mime: 'image/jpeg', datos: u }));
      if (Object.keys(cuerpo).length === 1) throw new Error('No cambió nada: corrija algún dato antes de enviar.');
      const r = await enviarCorreccion(id, cuerpo, $('#crTag').selectedOptions[0]?.textContent.split(' · ')[0]);
      if (!r) return;
      toast(r.estado === 'pendiente' ? '✓ Corrección enviada: espera la aprobación del ingeniero.' : r.pruebas > 1 ? '✓ Pruebas intercambiadas y corregidas.' : '✓ Prueba corregida.');
      irA('#/prueba/' + id);
    } catch (e) { $('#crErr').textContent = e.message; }
    finally { if (b.isConnected) { b.disabled = false; b.textContent = 'Enviar corrección'; actualizar(); } }
  };
}

// Envía la corrección. Si el tag correcto ya tiene una prueba en la ronda (409 con «conflicto»), el técnico elige: intercambiarlas
// (lo típico cuando se confundieron dos tags) o dejar las dos. Devuelve la respuesta de TRAZA, o null si no eligió.
async function enviarCorreccion(id, cuerpo, destino, conflicto = null) {
  const r = await fetch(`/api/ct/pruebas/${enc(id)}/corregir`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ ...cuerpo, conflicto }) });
  const d = await r.json().catch(() => ({}));
  if (r.status === 409 && d.conflicto && !conflicto) {
    const o = d.conflicto, dest = destino || 'Ese tag';
    const eleccion = await new Promise(res => {
      let elegido = null;
      dialogo('El tag ya tiene una prueba en esta ronda', `<div class="sub" style="margin-bottom:8px"><b>${esc(dest)}</b> ya tiene otra prueba en esta ronda (${fFecha(o.inicio)} · ${esc(o.estado)}).</div>
        <label class="opcion"><input type="radio" name="conf" value="intercambiar" checked> <b>Intercambiar:</b> esa prueba pasa a ${esc(d.tag_anterior || 'el tag actual')} (lo típico cuando se confundieron dos tags)</label>
        <label class="opcion"><input type="radio" name="conf" value="dejar"> <b>Dejar las dos</b> pruebas en ${esc(dest)}</label>`, {
        ok: 'Continuar', alAceptar: fd => { elegido = fd.get('conf'); }
      });
      $('#dlg').addEventListener('close', () => res(elegido), { once: true });
    });
    return eleccion ? enviarCorreccion(id, cuerpo, destino, eleccion) : null;
  }
  if (!r.ok) throw new Error(d.error || 'HTTP ' + r.status);
  return d;
}

RUTAS.push([/^#\/temperatura\/corregir\/([0-9a-f-]{36})$/, vTempCorregir]);
