/* TRAZA Estación · corregir una prueba de presión ya enviada (28-12-2026, docs/PLAN_SENSORES_EN_TAG.md).
   Como en temperatura (correccion.js): lo medido no cambia; TRAZA (Gestor CP) guarda una revisión nueva con su motivo.
     - se corrige el tag (solo tags de la misma ronda; la prueba conserva los datos de su sensor y pasan al tag nuevo si es su prueba más reciente),
       la marca, el modelo y la serie del sensor de la prueba, las observaciones de la ficha y las del técnico, y se pueden agregar fotos;
     - si la prueba ya está aprobada, la corrección espera al ingeniero (en TRAZA → Verificaciones de presión); mientras tanto sigue vigente la aprobada.
   Va por el puente /api/cp (POST pruebas/<id>/corregir); el registro de esta PC no cambia (su huella es la de lo que se envió). */
'use strict';

async function vCpCorregir(v, id) {
  const d = await cp('pruebas/' + enc(id)), p = d.prueba, s = d.sensor || {}, ficha = d.ficha || {};
  if (p.estado === 'rechazada') throw new Error('Esta prueba fue rechazada por el ingeniero: no se corrige, hay que repetirla.');
  if (p.estado === 'anulada') throw new Error('Esta prueba está anulada.');
  if (p.correccion_pendiente > 0) throw new Error('Esta prueba ya tiene una corrección esperando la aprobación del ingeniero.');
  const tags = p.ronda_id ? ((await cp('rondas/' + p.ronda_id).catch(() => ({ tags: [] }))).tags || [])
    : await cp('tags?' + new URLSearchParams({ central: p.central || '' })).catch(() => []);
  const opc = [...new Map(tags.filter(t => t.tid).map(t => [t.tid, t])).values()].sort((a, b) => String(a.tag).localeCompare(String(b.tag)));
  if (p.tid && !opc.some(t => t.tid === p.tid)) opc.unshift({ tid: p.tid, tag: p.tag_nombre });
  const nuevas = [];
  v.innerHTML = `<div class="panel"><div class="cabecera"><div><h2>Corregir prueba · ${esc(p.tag_nombre || 'sin tag')} ${chipRes(p.resultado)}${p.rev > 0 ? ' ' + chip('info', 'Rev. ' + p.rev) : ''}</h2>
        <div class="sub">Presión · ${esc(p.central || '')} · ${fFecha(p.inicio)} · ${esc(TIPO[p.tipo] || p.tipo)}</div></div>
      <div class="fila"><a class="boton" href="#/pruebas">Mis pruebas</a>${volver('#/prueba/' + enc(id), 'La prueba')}</div></div>
      <div class="aviso"><b>No se mide de nuevo:</b> lo medido y el resultado quedan igual. Se corrigen el tag, los datos del sensor de la prueba y la ficha, y TRAZA guarda una revisión nueva con su motivo.
        ${p.estado === 'aprobada' ? '<br>Como ya está <b>aprobada</b>, la corrección necesita la aprobación del ingeniero; mientras tanto sigue vigente la versión aprobada.' : ''}</div></div>
    <form id="fCorrCp" class="panel" novalidate>
      <h3 style="margin-top:0">1. Tag de la prueba</h3>
      <label>Tag ${p.ronda_id ? '<span class="sub">(solo tags de la misma ronda: la ronda no se cambia)</span>' : ''}</label>
      <select name="tid">${opc.map(t => `<option value="${esc(t.tid)}" ${t.tid === p.tid ? 'selected' : ''}>${esc(t.tag || t.tid)}${t.descripcion ? ' · ' + esc(t.descripcion) : ''}</option>`).join('')}</select>
      <div class="sub">Si elige otro tag, la prueba conserva los datos de su sensor y pasan a ese tag si es su prueba más reciente (no se permite si ese tag tiene una prueba más reciente).</div>
      <h3>2. Sensor de la prueba</h3>
      <div class="campos-t"><label>Marca<input name="marca" value="${esc(s.marca || '')}" maxlength="100"></label><label>Modelo<input name="modelo" value="${esc(s.modelo || '')}" maxlength="100"></label>
        <label>Serie<input name="serie" value="${esc(s.serie || '')}" maxlength="100"></label></div>
      <div class="sub">Se corrigen en la prueba y, si es la más reciente del tag, también en los datos del sensor del tag. Para el rango o la tolerancia use «Actualizar datos del sensor» en el tag (no cambia una prueba ya hecha).</div>
      <h3>3. Ficha</h3>
      <label>Observaciones del sensor</label><textarea name="obsficha" maxlength="2000">${esc(ficha.observaciones || '')}</textarea>
      <div class="sub" style="margin-top:6px">Fotos de la prueba (no se pueden quitar: son evidencia)</div>
      <div class="fotos">${(d.fotos || []).map(x => `<figure><a href="/api/cp/pruebas/${enc(id)}/fotos/${x.n}" target="_blank" rel="noopener"><img src="/api/cp/pruebas/${enc(id)}/fotos/${x.n}" alt="Foto ${x.n}"></a></figure>`).join('') || '<div class="sub">La prueba no tiene fotos.</div>'}</div>
      <div class="sub" style="margin-top:6px">Fotos nuevas (hasta 3)</div><div class="fotos" id="ccFotos"></div>
      <div class="fila" style="margin-top:6px"><input type="file" id="ccArch" accept="image/*" multiple hidden><button type="button" id="ccBArch">Agregar foto…</button></div>
      <h3>4. Informe y motivo</h3>
      <label>Observaciones del técnico (las del informe)</label><textarea name="notas" maxlength="2000">${esc(d.notas || '')}</textarea>
      <label>Motivo de la corrección *</label><textarea name="motivo" maxlength="1000" placeholder="Qué estaba mal y por qué se corrige (al menos 5 letras)"></textarea>
      <div class="msg-error" id="ccErr"></div>
      <div class="acciones"><a class="boton" href="#/prueba/${enc(id)}">Cancelar</a><button class="primario" id="ccEnviar">Enviar corrección</button></div>
    </form>`;
  const f = $('#fCorrCp');
  const pintarFotos = () => {
    $('#ccFotos').innerHTML = nuevas.map((u, i) => `<figure><img src="${u}" alt="Foto nueva ${i + 1}"><button type="button" class="chico" data-i="${i}" title="Quitar la foto">✕</button></figure>`).join('') || '<div class="sub">Ninguna.</div>';
    $('#ccBArch').disabled = nuevas.length >= 3;
  };
  $('#ccFotos').onclick = e => { const b = e.target.closest('button'); if (b) { nuevas.splice(+b.dataset.i, 1); pintarFotos(); } };
  $('#ccBArch').onclick = () => $('#ccArch').click();
  $('#ccArch').onchange = async e => { for (const a of e.target.files) { if (nuevas.length >= 3) { toast('Máximo 3 fotos nuevas.', true); break; } try { nuevas.push(await reducirFoto(a)); } catch { toast('No se pudo leer la imagen.', true); } } e.target.value = ''; pintarFotos(); };
  pintarFotos();
  f.onsubmit = async ev => {
    ev.preventDefault(); $('#ccErr').textContent = '';
    const val = k => String(f[k].value || '').trim(), cuerpo = { motivo: val('motivo') };
    if (cuerpo.motivo.length < 5) { $('#ccErr').textContent = 'Escriba el motivo de la corrección (al menos 5 letras).'; return; }
    if (val('tid') && val('tid') !== p.tid) cuerpo.tid = val('tid');
    const sen = {}; for (const k of ['marca', 'modelo', 'serie']) if (val(k) !== (s[k] || '')) sen[k] = val(k);
    if (Object.keys(sen).length) cuerpo.sensor = sen;
    if (val('obsficha') !== (ficha.observaciones || '')) cuerpo.observaciones_ficha = val('obsficha');
    if (val('notas') !== (d.notas || '')) cuerpo.notas = val('notas');
    if (nuevas.length) cuerpo.fotos_nuevas = nuevas;
    if (Object.keys(cuerpo).length === 1) { $('#ccErr').textContent = 'No cambió nada: corrija algún dato antes de enviar.'; return; }
    const b = $('#ccEnviar'); b.disabled = true; b.textContent = 'Enviando…';
    try {
      const r = await cp(`pruebas/${enc(id)}/corregir`, { json: cuerpo });
      toast(r.estado === 'pendiente' ? '✓ Corrección enviada: espera la aprobación del ingeniero.' : `✓ Prueba corregida (revisión ${r.rev}).`);
      irA('#/prueba/' + id);
    } catch (e) { $('#ccErr').textContent = e.message; }
    finally { if (b.isConnected) { b.disabled = false; b.textContent = 'Enviar corrección'; } }
  };
}

RUTAS.push([/^#\/presion\/corregir\/([0-9a-f-]{36})$/, vCpCorregir]);
