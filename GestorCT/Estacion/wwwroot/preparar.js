'use strict';
/* Gestor CT · Estación · "Preparar prueba" y franja del trabajo en la página Prueba.
   Flujo: Inicio / Tags → Preparar prueba (#/preparar/TID, o #/preparar/libre[/ID] para una prueba libre) → Prueba.
   Antes de probar es obligatoria la ficha del sensor:
     1. Datos técnicos (se revisan y corrigen; marca, modelo y serie son OPCIONALES desde el 30-11-2026: casi nunca vienen en el sensor.
        Si el sensor ya tiene serie, no se cambia aquí: otro sensor físico es un cambio de sensor; si no tiene, se puede escribir si se encuentra).
     2. Inspección: 1 a 3 fotos, revisión visual (vaina, cabezal, cable) y observaciones. (Sin as-found / as-left: el elemento no se ajusta.)
     3. Confirmaciones: la serie del sensor físico coincide (solo si tiene serie) y las dimensiones corresponden.
   Al guardar se fija el trabajo en el motor (POST /api/trabajo con la ficha). La ficha viaja dentro del JSON de la prueba (fotos incluidas,
   cubiertas por la huella SHA-256) y el servidor la vuelve a validar. Lo escrito se guarda como borrador en esta PC hasta terminar. */

const REVISION_VISUAL = [
  ['vaina', 'Vaina / funda', 'Sin golpes, dobleces ni corrosión'],
  ['cabezal', 'Cabezal y borneras', 'Tapa, borneras y prensaestopas en buen estado'],
  ['cable', 'Cable y conexión', 'Aislamiento sin cortes; conexión firme']];
const OPC_REVISION = [['bien', 'Bien'], ['danado', 'Con daño'], ['na', 'No aplica']];
const MAX_FOTOS = 3, LADO_FOTO = 1600, CALIDAD_FOTO = 0.85;
let prep = null;   // { tid, libre, tag, sensor, asig, libres, fotos: [dataURL] }

/* ---------- Borrador local (por tag, o por sensor en prueba libre) ---------- */
const claveBorrador = () => prep && !prep.corr && ('ct.ficha.' + (prep.libre ? 'libre.' + (prep.sensor?.id || '') : prep.tid));   // corrección: sin borrador
function leerFormFicha() {
  const fm = $('ppForm'); if (!fm) return null;
  const val = n => fm.querySelector(`[name="${n}"]`);
  return {
    revision: Object.fromEntries(REVISION_VISUAL.map(([k]) => [k, fm.querySelector(`[name="rev_${k}"]:checked`)?.value || ''])),
    observaciones: val('observaciones')?.value || '', motivo: val('motivo')?.value || '',
    serieOk: val('serieOk') ? val('serieOk').checked : null, dimOk: !!val('dimOk')?.checked,   // serieOk: null si el sensor no tiene serie (no se pregunta)
    sensorCambio: fm.querySelector('[name="sensorCambio"]:checked')?.value || '',   // 'mismo' | 'cambiado' | '' (sin responder)
    notasCorr: val('notasCorr')?.value ?? null, motivoCorr: val('motivoCorr')?.value ?? null   // solo al corregir una prueba
  };
}
function guardarBorrador() {
  const k = claveBorrador(), d = leerFormFicha(); if (!k || !d) return;
  const datos = { ...d, fotos: prep.fotos, t: Date.now() };
  try { localStorage.setItem(k, JSON.stringify(datos)); }
  catch { try { localStorage.setItem(k, JSON.stringify({ ...datos, fotos: [] })); } catch { } }   // sin espacio: se guarda sin las fotos
}
function leerBorrador() {
  try { const d = JSON.parse(localStorage.getItem(claveBorrador()) || 'null'); return d && Date.now() - d.t < 7 * 864e5 ? d : null; } catch { return null; }
}
function borrarBorrador() { try { localStorage.removeItem(claveBorrador()); } catch { } }

/* ---------- Página ---------- */
async function pintarPreparar(resto) {
  const v = $('pgPreparar');
  const migas = '<div class="migas"><a href="#/inicio">← Inicio</a></div>';
  if (!YO || ctError) { v.innerHTML = `${migas}<div class="tarjeta"><p class="${ctError ? 'no' : 'nota'}">${esc(ctError || 'Conectando con el servidor del Gestor CT…')}</p></div>`; return; }
  if (resto[0] === 'corregir') return pintarCorreccion(resto[1]);   // corregir una prueba ya enviada: no toca el pozo (se puede con una prueba en curso)
  if (estado?.barrido?.activo) {
    v.innerHTML = `${migas}<div class="tarjeta"><p><b>Hay una prueba en curso.</b> Termine o detenga esa prueba antes de preparar otro tag.</p><div class="botones"><a class="boton primario" href="#/prueba">Ver la prueba</a></div></div>`;
    return;
  }
  const libre = resto[0] === 'libre';
  v.innerHTML = `${migas}<p class="nota">Cargando…</p>`;
  try {
    prep = { libre, tid: libre ? null : resto[0], tag: null, sensor: null, asig: null, libres: [], fotos: [] };
    if (libre) {
      prep.libres = await ct('sensores?libres=true');
      const sid = resto[1] || '';
      if (sid) prep.sensor = (await ct('sensores/' + sid)).sensor;
    } else {
      const [d, asig] = await Promise.all([ct('tags/' + enc(prep.tid)), ct('tags/' + enc(prep.tid) + '/asignacion')]);
      prep.tag = d.tag; prep.asig = asig;
      const act = d.instalaciones.find(i => !i.hasta);
      if (act) prep.sensor = (await ct('sensores/' + act.sensor_id)).sensor;
    }
  } catch (e) { v.innerHTML = `${migas}<div class="tarjeta"><p class="no">${esc(e.message)}</p></div>`; return; }
  const b = leerBorrador(); if (b?.fotos?.length) prep.fotos = b.fotos.slice(0, MAX_FOTOS);
  pintarFormPreparar(b);
}

function pintarFormPreparar(b) {
  const v = $('pgPreparar'), s = prep.sensor, t = prep.tag, tr = estado?.trabajo, corr = prep.corr;
  const fuera = !corr && !prep.libre && !prep.asig?.en_ronda;
  const vigente = !corr && tr?.ficha && (prep.libre ? tr.libre && tr.sensorId === s?.id : !tr.libre && tr.tid === prep.tid);
  const titulo = prep.libre ? 'Prueba libre (sensor sin tag)' : `<span class="mono">${esc(t?.tag || '')}</span>`;
  const pc = corr?.p;
  v.innerHTML = `<div class="migas"><a href="${corr ? '#/pruebas' : '#/inicio'}">← ${corr ? 'Mis pruebas' : 'Inicio'}</a></div>
    <div class="pg-cab"><h2>${corr ? 'Corregir prueba' : 'Preparar prueba'} · ${titulo}</h2>
      ${corr ? `<span class="pill ${pc.estado === 'aprobada' ? 'ok' : 'warn'}">${pc.estado === 'aprobada' ? 'Aprobada' : 'Por aprobar'}</span>${pc.rev > 0 ? ` <span class="pill">Rev. ${pc.rev}</span>` : ''}`
        : prep.libre ? '' : fuera ? '<span class="pill warn">Fuera de ronda</span>' : `<span class="pill ok">Ronda ${esc(prep.asig.ronda?.nombre || '')}</span>`}</div>
    ${corr ? `<div class="aviso-fuera"><b>Corrigiendo la prueba del ${new Date(pc.inicio).toLocaleString()}</b> (${esc(TIPO_PRUEBA[pc.tipo] || pc.tipo)} · ${esc(RESULTADO[pc.resultado]?.[0] || pc.resultado)}).
        <b>No se mide de nuevo:</b> lo medido queda igual; se corrigen el tag, los datos del sensor y la ficha, y queda como una revisión nueva con su motivo.
        ${pc.estado === 'aprobada' ? '<br>Como ya está <b>aprobada</b>, la corrección necesita la aprobación del ingeniero; mientras tanto sigue vigente la versión aprobada.' : ''}</div>`
      : `<p class="nota">${prep.libre ? '' : `${esc(t.central)}${t.descripcion ? ' · ' + esc(t.descripcion) : ''} · `}Antes de probar, complete la <b>ficha del sensor</b> que va a poner en el pozo. Sin la ficha no se puede iniciar la prueba.</p>`}
    ${vigente ? `<div class="aviso-ok">✔ Este ${prep.libre ? 'sensor' : 'tag'} ya tiene la ficha lista (guardada a las ${new Date(tr.ficha.preparada).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })}).
      <a class="boton primario" href="#/prueba">Ir a la prueba →</a> <span class="nota">Si algo cambió, corrija la ficha abajo y vuelva a guardarla.</span></div>` : ''}
    <form id="ppForm" class="prep" novalidate>
      ${corr ? `<section class="tarjeta"><h3><span class="paso-mini">0</span>Tag de la prueba</h3>
        <div class="ct-form"><label>Central<select id="pcCentral">${corr.centrales.map(c => `<option${c.central === corr.central ? ' selected' : ''}>${esc(c.central)}</option>`).join('')}</select></label>
          <label class="ancho">Tag correcto<select id="pcTag">${corr.tags.some(x => x.tid === prep.tid) ? "" : "<option value=\"\">— Elija el tag —</option>"}${corr.tags.map(x => `<option value="${esc(x.tid)}"${x.tid === prep.tid ? ' selected' : ''}>${esc(x.tag)} · ${esc(x.descripcion || '')}</option>`).join('')}</select></label></div>
        <p class="nota">${prep.tid !== pc.tid ? `<b>Antes: ${esc(pc.tag_nombre || 'sin tag')}.</b> ` : ''}Si elige otro tag, la prueba toma el sensor instalado en ese tag. Si ese tag ya tiene una prueba en la ronda, se le preguntará si intercambiarlas.</p></section>` : ''}
      ${fuera ? `<div class="aviso-fuera"><b>⚠ Este tag no está en una ronda en curso asignada a usted.</b> La prueba quedará marcada como <b>fuera de ronda</b>.
        <label class="obligatorio bloque">Motivo<textarea name="motivo" maxlength="500" placeholder="Reemplazo del sensor por falla, solicitud de operación…">${esc(b?.motivo || (tr?.tid === prep.tid ? tr?.motivoFueraRonda || '' : ''))}</textarea></label></div>` : ''}
      <div class="prep-rejilla">
        <section class="tarjeta">
          <div class="cabecera-tarjeta"><h3><span class="paso-mini">1</span>Datos técnicos del sensor</h3>
            ${corr ? '' : prep.libre ? '<button type="button" id="ppNuevo">Nuevo sensor…</button>' : `<button type="button" id="ppCambio">${s ? 'Es otro sensor (cambio)…' : 'Registrar sensor…'}</button>`}</div>
          ${corr && s ? '<p class="nota">Si corrige un dato del sensor, se corrige también en el <b>catálogo</b> (afecta las pruebas futuras de este sensor). La clase de aquí es la que se usa para evaluar la prueba (NA = clase C).</p>' : ''}
          ${prep.libre ? `<label class="bloque">Sensor libre (sin tag)<select id="ppLibre"><option value="">— Elija el sensor —</option>
            ${prep.libres.map(x => `<option value="${x.id}" ${x.id === s?.id ? 'selected' : ''}>${esc(nombreSensor(x))} · ${esc(x.serie || 'sin serie')} (n.º ${x.id})</option>`).join('')}</select></label>` : ''}
          ${s ? camposSensorPreparar(s) : `<p class="no">${prep.libre ? 'Elija el sensor o registre uno nuevo.' : 'Este tag no tiene sensor registrado. Use “Registrar sensor…”.'}</p>`}
        </section>
        <section class="tarjeta">
          <h3><span class="paso-mini">2</span>Inspección del sensor</h3>
          <div class="subtitulo">Fotos del sensor <span class="nota">${corr ? `(las de la prueba no se pueden quitar: son evidencia; puede agregar hasta ${MAX_FOTOS})` : `(1 a ${MAX_FOTOS}; obligatoria al menos una)`}</span></div>
          ${corr ? `<div class="fotos">${(corr.ficha.fotos || []).map(x => `<figure><a href="/api/ct/pruebas/${enc(pc.id)}/fotos/${x.n}" target="_blank" rel="noopener"><img src="/api/ct/pruebas/${enc(pc.id)}/fotos/${x.n}" alt="Foto ${x.n} de la prueba"></a></figure>`).join('') || '<p class="nota">La prueba no tiene fotos.</p>'}</div>
            <div class="subtitulo">Fotos nuevas</div>` : ''}
          <div class="fotos" id="ppFotos"></div>
          <div class="botones"><button type="button" id="ppFotoArchivo">Agregar foto…</button><button type="button" id="ppFotoCamara">Tomar con la cámara</button>
            <input type="file" id="ppArchivo" accept="image/*" multiple hidden></div>
          <div class="subtitulo">Revisión visual</div>
          <table class="tabla compacta revision"><tbody>${REVISION_VISUAL.map(([k, et, ay]) => `<tr><td><b>${et}</b><div class="nota">${ay}</div></td>
            <td class="opciones">${OPC_REVISION.map(([vv, tt]) => `<label class="opcion ${vv}"><input type="radio" name="rev_${k}" value="${vv}" ${b?.revision?.[k] === vv ? 'checked' : ''}>${tt}</label>`).join('')}</td></tr>`).join('')}</tbody></table>
          <label class="bloque obligatorio">Observaciones del sensor
            <textarea name="observaciones" maxlength="2000" placeholder="Estado general, marcas, daños, lo que vio al sacarlo…">${esc(b?.observaciones || '')}</textarea></label>
          <div class="botones"><button type="button" id="ppSinObs">Sin observaciones</button></div>
        </section>
      </div>
      ${corr ? `<section class="tarjeta"><h3><span class="paso-mini">3</span>Informe y motivo</h3>
        <label class="bloque">Observaciones del técnico (las del informe)<textarea name="notasCorr" maxlength="2000">${esc(pc.notas || '')}</textarea></label>
        <label class="bloque obligatorio">Motivo de la corrección<textarea name="motivoCorr" maxlength="1000" placeholder="Ej.: se confundieron los sensores de METAL y ACEITE al asignar la prueba; la clase real del sensor es C…"></textarea></label></section>` : ''}
      <div class="tarjeta prep-pie">
        <div id="ppFaltan" class="faltan"></div>
        ${corr ? '<a class="boton" href="#/pruebas">Cancelar</a>' : ''}
        <button type="submit" class="primario" id="ppListo">${corr ? 'Enviar corrección' : 'Guardar ficha e ir a la prueba'}</button>
      </div>
    </form>`;
  const fm = $('ppForm');
  if (s && b) { if (fm.serieOk) fm.serieOk.checked = !!b.serieOk; fm.dimOk.checked = !!b.dimOk; const rc = fm.querySelector(`[name="sensorCambio"][value="${b.sensorCambio}"]`); if (rc) rc.checked = true; }
  // «Se cambió por otro»: recuerda registrar el cambio y abre el diálogo de cambio de sensor (una vez por elección).
  const verCambio = () => { const n = $('ppCambioNota'); if (n) n.hidden = leerFormFicha()?.sensorCambio !== 'cambiado'; };
  fm.querySelectorAll('[name="sensorCambio"]').forEach(r => r.addEventListener('change', () => { verCambio(); if (!corr && r.checked && r.value === 'cambiado') { guardarBorrador(); cambiarSensorTag(); } }));
  verCambio();
  pintarFotos(); actualizarFaltan();
  fm.oninput = fm.onchange = () => { actualizarFaltan(); guardarBorrador(); };
  fm.onsubmit = ev => { ev.preventDefault(); corr ? enviarCorreccion() : guardarFicha(); };
  if (corr) {
    // Cambio de central o de tag: se carga el sensor instalado en el tag elegido, sin perder lo escrito en la ficha.
    $('pcCentral').onchange = async () => { corr.central = $('pcCentral').value; corr.tags = await ct('tags?central=' + enc(corr.central)); const pv = leerFormFicha(); pintarFormPreparar(pv); };
    $('pcTag').onchange = () => elegirTagCorreccion($('pcTag').value).catch(e => aviso('error', e.message));
    const ncm = fm.querySelector('[name=notasCorr]'), mcm = fm.querySelector('[name=motivoCorr]');
    if (b?.notasCorr != null) ncm.value = b.notasCorr; if (b?.motivoCorr != null) mcm.value = b.motivoCorr;
    const cn = $('ppCambioNota'); if (cn) cn.textContent = 'Si el sensor físico era otro, elija arriba el tag correcto (toma el sensor instalado en ese tag) o registre el cambio de sensor en el tag.';
  }
  $('ppSinObs').onclick = () => { fm.observaciones.value = 'Sin observaciones.'; fm.dispatchEvent(new Event('input')); };
  $('ppFotoArchivo').onclick = () => $('ppArchivo').click();
  $('ppArchivo').onchange = async ev => { for (const a of [...ev.target.files]) await agregarFoto(a); ev.target.value = ''; };
  $('ppFotoCamara').onclick = abrirCamara;
  const sl = $('ppLibre'); if (sl) sl.onchange = () => irA('#/preparar/libre' + (sl.value ? '/' + sl.value : ''));
  const bn = $('ppNuevo'); if (bn) bn.onclick = () => formSensor(null, r => irA('#/preparar/libre/' + r.id));
  const bc = $('ppCambio'); if (bc) bc.onclick = cambiarSensorTag;
  const se = fm.querySelector('[name=serie]'), st = $('ppSerieTxt'); if (se && st) se.oninput = () => { st.textContent = se.value.trim() || '—'; };
}

/* Datos técnicos dentro de la página (los mismos campos del formulario del sensor). Marca, modelo y serie son opcionales: si el sensor
   ya tiene una serie registrada, no se cambia aquí (otro sensor físico = «Es otro sensor (cambio)»); si no tiene, se puede escribir. */
function camposSensorPreparar(s) {
  const conSerie = serieValida(s.serie);
  const grupos = CAMPOS_SENSOR.map(([g, cs]) => `<fieldset><legend>${g}</legend>${cs.map(c => {
    let h = campoSensor(c, s);
    if (c[0] === 'serie' && conSerie) h = h.replace('<input ', '<input readonly title="Para otro sensor físico use “Es otro sensor (cambio)”" ');
    return h;
  }).join('')}</fieldset>`).join('');
  return `
    <div class="ct-form">${grupos}<label class="ancho">Notas del sensor<textarea name="notas" maxlength="1000">${esc(s.notas || '')}</textarea></label></div>
    <div class="confirmaciones">
      ${prep.libre ? '' : `<div class="pregunta-cambio obligatorio"><b>¿Se cambió el sensor o es el mismo que tenía el tag?</b>
        <div class="opciones-cambio"><label class="opcion"><input type="radio" name="sensorCambio" value="mismo"> Es el mismo sensor</label>
          <label class="opcion"><input type="radio" name="sensorCambio" value="cambiado"> Se cambió por otro</label></div>
        <div class="nota" id="ppCambioNota" hidden>Registre el sensor nuevo con «Es otro sensor (cambio)…» (arriba): el anterior queda en el historial del tag.</div></div>`}
      ${conSerie ? `<label class="check"><input type="checkbox" name="serieOk"> Verifiqué en el sensor físico que su serie es <b class="mono" id="ppSerieTxt">${esc(s.serie)}</b></label>`
        : '<p class="nota" style="margin:0">Este sensor no tiene serie registrada (es opcional: casi nunca viene en el sensor). Si la encuentra, escríbala arriba.</p>'}
      <label class="check"><input type="checkbox" name="dimOk"> Las dimensiones de arriba corresponden al sensor (las medí o las corregí)</label>
    </div>`;
}

/* ---------- Fotos: archivo o cámara de la PC; se reducen a 1600 px (JPEG) antes de guardarlas ---------- */
function pintarFotos() {
  const box = $('ppFotos'); if (!box) return;
  box.innerHTML = prep.fotos.length ? prep.fotos.map((u, i) => `<figure><img src="${u}" alt="Foto ${i + 1} del sensor" title="Clic para ver la foto grande"><button type="button" class="btn-icono" data-quitar="${i}" title="Quitar la foto" aria-label="Quitar la foto ${i + 1}">✕</button></figure>`).join('')
    : '<p class="nota">Sin fotos todavía.</p>';
  box.querySelectorAll('[data-quitar]').forEach(x => x.onclick = () => { prep.fotos.splice(+x.dataset.quitar, 1); pintarFotos(); actualizarFaltan(); guardarBorrador(); });
  $('ppFotoArchivo').disabled = $('ppFotoCamara').disabled = prep.fotos.length >= MAX_FOTOS;
}
function reducir(fuente, w, h) {
  const k = Math.min(1, LADO_FOTO / Math.max(w, h)), c = document.createElement('canvas');
  c.width = Math.round(w * k); c.height = Math.round(h * k);
  c.getContext('2d').drawImage(fuente, 0, 0, c.width, c.height);
  return c.toDataURL('image/jpeg', CALIDAD_FOTO);
}
async function agregarFoto(archivo) {
  if (prep.fotos.length >= MAX_FOTOS) { aviso('warn', `Máximo ${MAX_FOTOS} fotos.`); return; }
  if (!archivo.type.startsWith('image/')) { aviso('error', 'Ese archivo no es una imagen.'); return; }
  try {
    const bmp = await createImageBitmap(archivo, { imageOrientation: 'from-image' });
    prep.fotos.push(reducir(bmp, bmp.width, bmp.height)); bmp.close();
  } catch (e) { aviso('error', 'No se pudo leer la imagen: ' + e.message); return; }
  pintarFotos(); actualizarFaltan(); guardarBorrador();
}
let camStream = null;
/* Cámara (28-11-2026): con varias cámaras (la de la PC y una USB) se elige en la lista de la ventana; la elegida se recuerda en
   este navegador. Si la recordada no está conectada, se abre la de siempre. Al conectar o desconectar una cámara, la lista se actualiza. */
const CAM_CLAVE = 'ct.camara';
/* Algunas webcams USB económicas abren sin error pero dan imagen negra a 1920×1080 (formato que el navegador no decodifica).
   Por eso se comprueba que lleguen cuadros con imagen y, si no, se prueban tamaños menores hasta que se vea. */
const CAM_TAMANOS = [[1920, 1080], [1280, 720], [640, 480], null];
let camInfo = '';
async function brilloCam(v, ms) {
  const fin = Date.now() + ms, c = document.createElement('canvas'); c.width = 64; c.height = 36;
  const g = c.getContext('2d', { willReadFrequently: true }); let b = -1;
  while (Date.now() < fin) {
    await new Promise(r => setTimeout(r, 250));
    if (!v.videoWidth) continue;
    g.drawImage(v, 0, 0, 64, 36); const px = g.getImageData(0, 0, 64, 36).data; let s = 0;
    for (let i = 0; i < px.length; i += 4) s += px[i] + px[i + 1] + px[i + 2];
    b = s / (px.length / 4) / 3; if (b > 4) return b;   // ya hay imagen
  }
  return b;   // -1: no llegó ningún cuadro; 0–4: llegan cuadros negros
}
async function abrirStream(deviceId) {
  camStream?.getTracks().forEach(t => t.stop()); camStream = null;
  const v = $('camVideo'); let ultimoError = null, negro = false;
  for (const tam of CAM_TAMANOS) {
    const t = tam ? { width: { ideal: tam[0] }, height: { ideal: tam[1] } } : {};
    let s;
    // Si Windows no entrega la cámara en 10 s (controlador trabado), no se queda pegado: se avisa.
    const pedido = navigator.mediaDevices.getUserMedia({ video: deviceId ? { deviceId: { exact: deviceId }, ...t } : { facingMode: 'environment', ...t }, audio: false });
    try { s = await Promise.race([pedido, new Promise((_, no) => setTimeout(() => no(Object.assign(new Error('la cámara no respondió en 10 s: desconecte y vuelva a conectar la webcam USB'), { name: 'NotAllowedError' })), 10000))]); }
    catch (e) { ultimoError = e; if (e.name === 'NotAllowedError' || e.name === 'NotFoundError' || e.name === 'OverconstrainedError') throw e; continue; }
    if (!$('dlgCamara').open) { s.getTracks().forEach(x => x.stop()); throw new Error('ventana cerrada'); }   // se cerró mientras se probaba
    camStream = s; v.srcObject = s; await v.play().catch(() => { });
    const b = await brilloCam(v, tam ? 3000 : 4000);
    if (b > 4 || !tam) { negro = !(b > 4); break; }
    s.getTracks().forEach(x => x.stop()); camStream = null;   // negra o sin cuadros: se prueba un tamaño menor
  }
  if (!camStream) throw ultimoError || new Error('la cámara no entregó imagen');
  const st = camStream.getVideoTracks()[0]?.getSettings() || {};
  camInfo = negro ? 'La cámara está entregando imagen NEGRA: revise la tapa del lente, el cable USB o pruebe otra cámara.' : `${v.videoWidth}×${v.videoHeight}`;
  return st.deviceId || '';
}
function msgCam() { return camInfo.startsWith('La cámara') ? camInfo : `Encuadre el sensor completo, con su placa o serie visible. (${camInfo})`; }
async function listarCamaras(actual) {
  const sel = $('camSelect'); if (!sel) return;
  const ds = (await navigator.mediaDevices.enumerateDevices()).filter(x => x.kind === 'videoinput');
  sel.innerHTML = ds.map((x, i) => `<option value="${esc(x.deviceId)}">${esc(x.label || 'Cámara ' + (i + 1))}</option>`).join('');
  sel.value = actual; $('camElegir').hidden = ds.length < 2;
}
async function abrirCamara() {
  const d = $('dlgCamara'); $('camMsg').textContent = 'Abriendo la cámara… (comprobando la imagen)'; d.showModal();
  let pref = null; try { pref = localStorage.getItem(CAM_CLAVE); } catch { }
  await listarCamaras(pref).catch(() => { });   // la lista se ve desde el inicio, para poder cambiar si una cámara no responde
  try {
    let actual;
    try { actual = await abrirStream(pref); } catch { actual = await abrirStream(null); }   // la recordada ya no está: la de siempre
    await listarCamaras(actual);
    $('camMsg').textContent = msgCam();
  } catch (e) { $('camMsg').textContent = 'No se pudo abrir la cámara (' + e.message + '). Use “Agregar foto…” con un archivo.'; }
}
$('camSelect').onchange = async ev => {
  const id = ev.target.value; try { localStorage.setItem(CAM_CLAVE, id); } catch { }
  $('camMsg').textContent = 'Cambiando de cámara… (comprobando la imagen)';
  try { await abrirStream(id); $('camMsg').textContent = msgCam(); }
  catch (e) { $('camMsg').textContent = 'No se pudo abrir esa cámara (' + e.message + '). ¿La usa otro programa?'; }
};
navigator.mediaDevices?.addEventListener?.('devicechange', () => { if ($('dlgCamara').open) listarCamaras($('camSelect').value).catch(() => { }); });
function cerrarCamara() { camStream?.getTracks().forEach(t => t.stop()); camStream = null; $('camVideo').srcObject = null; if ($('dlgCamara').open) $('dlgCamara').close(); }
$('btnCamCancelar').onclick = cerrarCamara;
$('dlgCamara').addEventListener('close', () => { camStream?.getTracks().forEach(t => t.stop()); camStream = null; });
/* Sonido de obturador al tomar la foto (28-11-2026): un "clic-clac" sintetizado (ruido breve), sin archivos de sonido. */
let audioCam = null;
function sonidoFoto() {
  try {
    audioCam ??= new (window.AudioContext || window.webkitAudioContext)();
    const ac = audioCam, n = Math.floor(ac.sampleRate * 0.16), b = ac.createBuffer(1, n, ac.sampleRate), x = b.getChannelData(0);
    for (let i = 0; i < n; i++) {
      const t = i / ac.sampleRate;
      // Dos golpes de ruido: apertura (0 ms) y cierre (75 ms), cada uno con caída rápida.
      const env = Math.exp(-t * 90) + (t > 0.075 ? 0.7 * Math.exp(-(t - 0.075) * 110) : 0);
      x[i] = (Math.random() * 2 - 1) * env;
    }
    const src = ac.createBufferSource(), f = ac.createBiquadFilter(), g = ac.createGain();
    f.type = 'bandpass'; f.frequency.value = 2600; f.Q.value = 0.8; g.gain.value = 0.9;
    src.buffer = b; src.connect(f).connect(g).connect(ac.destination); src.start();
  } catch { /* sin audio: la foto se toma igual */ }
}
$('btnCamCapturar').onclick = () => {
  const vd = $('camVideo'); if (!camStream || !vd.videoWidth) return;
  sonidoFoto();
  prep.fotos.push(reducir(vd, vd.videoWidth, vd.videoHeight)); cerrarCamara(); pintarFotos(); actualizarFaltan(); guardarBorrador();
};

/* ---------- Validación (en vivo) y guardado ---------- */
function leerSensorForm() {
  const fm = $('ppForm'), o = {};
  for (const [, cs] of CAMPOS_SENSOR) for (const [k] of cs) o[k] = String(fm.querySelector(`[name="${k}"]`)?.value ?? '').trim();
  o.notas = String(fm.querySelector('[name=notas]')?.value ?? '').trim();
  for (const k of ['r0', 'hilos', 'r_cable_ohm', 'cable_m', 'rango_min', 'rango_max']) o[k] = o[k] === '' ? null : Number(o[k].replace(',', '.'));
  return o;
}
function faltantesFicha() {
  const s = prep.sensor, fm = $('ppForm'), d = leerFormFicha(), fa = [];
  if (!s) return [prep.libre ? 'Elija el sensor' : 'Registre el sensor del tag'];
  const o = leerSensorForm();
  if (o.tipo !== 'RTD') fa.push('Tipo RTD (por ahora la Estación solo prueba RTD)');
  if (o.tipo === 'RTD' && (o.r0 == null || o.hilos == null || !o.clase)) fa.push('R0, hilos y clase IEC 60751');
  if (!prep.libre && !d.sensorCambio) fa.push('Responder si se cambió el sensor o es el mismo que tenía');
  if (d.serieOk === false) fa.push('Confirmar la serie del sensor físico');
  if (!d.dimOk) fa.push('Confirmar las dimensiones');
  if (!prep.fotos.length && !prep.corr?.ficha?.fotos?.length) fa.push('Al menos una foto del sensor');
  if (prep.corr && !prep.tid) fa.push('Elegir el tag correcto');
  if (prep.corr && (d.motivoCorr || '').trim().length < 5) fa.push('El motivo de la corrección');
  const sinRev = REVISION_VISUAL.filter(([k]) => !d.revision[k]).map(([, t]) => t.toLowerCase());
  if (sinRev.length) fa.push('Revisión visual: ' + sinRev.join(', '));
  const obs = d.observaciones.trim();
  if (obs.length < 3) fa.push('Observaciones (o “Sin observaciones”)');
  else if (Object.values(d.revision).includes('danado') && obs.length < 10) fa.push('Describir el daño en las observaciones');
  if (fm.motivo && d.motivo.trim().length < 3) fa.push('Motivo de la prueba fuera de ronda');
  return fa;
}
function actualizarFaltan() {
  const fa = faltantesFicha(), box = $('ppFaltan'); if (!box) return;
  box.innerHTML = fa.length ? `<b>Falta para ${prep.corr ? 'enviar la corrección' : 'poder probar'} (${fa.length}):</b><ul>${fa.map(x => `<li>${esc(x)}</li>`).join('')}</ul>` : '<b class="ok-txt">✔ Ficha completa.</b>';
}
const CAMPOS_EDITABLES = () => [...CAMPOS_SENSOR.flatMap(([, cs]) => cs.map(c => c[0])), 'notas'];
async function guardarFicha() {
  const fa = faltantesFicha();
  if (fa.length) { actualizarFaltan(); $('ppFaltan').scrollIntoView({ block: 'center', behavior: 'smooth' }); aviso('warn', 'La ficha está incompleta: ' + fa[0] + (fa.length > 1 ? ` (y ${fa.length - 1} más)` : '') + '.'); return; }
  const btn = $('ppListo'); btn.disabled = true; btn.textContent = 'Guardando…';
  try {
    // 1) Datos técnicos: si se corrigieron, se actualizan en el servidor (queda en la bitácora del sensor).
    const o = leerSensorForm(), s = prep.sensor;
    const cambio = CAMPOS_EDITABLES().some(k => String(o[k] ?? '') !== String(s[k] ?? ''));
    if (cambio) prep.sensor = await ct('sensores/' + s.id, { method: 'PUT', json: { ...s, ...o } });
    // 2) Trabajo con la ficha: el motor lo valida (y el servidor otra vez al recibir la prueba).
    const d = leerFormFicha();
    await api('/api/trabajo', {
      tid: prep.libre ? null : prep.tid, libre: prep.libre, sensorId: prep.sensor.id, momento: '', motivoFueraRonda: $('ppForm').motivo ? d.motivo.trim() : null,
      // serieConfirmada: la casilla, o la serie recién escrita (la leyó del sensor físico); sin serie no se confirma nada.
      ficha: { observaciones: d.observaciones.trim(), revision: d.revision, serieConfirmada: d.serieOk ?? (serieValida(o.serie) && !serieValida(s.serie)), dimensionesConfirmadas: d.dimOk, sensorCambiado: prep.libre ? null : d.sensorCambio === 'cambiado', fotos: prep.fotos.map(u => ({ datos: u })) }
    });
    borrarBorrador();
    aviso('ok', '✓ Ficha guardada. Ahora conecte el pozo y configure la prueba.', 4000);
    irA('#/prueba');
  } catch (e) { aviso('error', e.message, 9000); }
  finally { btn.disabled = false; btn.textContent = 'Guardar ficha e ir a la prueba'; }
}

/* Cambio (o alta) del sensor instalado en el tag: un sensor libre o uno nuevo. Queda en el historial del tag. */
async function cambiarSensorTag() {
  const t = prep.tag, s = prep.sensor;
  const libres = await ct('sensores?libres=true').catch(() => []);
  dialogoCT(`${s ? 'Cambiar' : 'Registrar'} el sensor de ${t.tag}`, `
    <p class="nota" style="margin:0 0 10px">${s ? `Sensor actual: ${esc(nombreSensor(s))} · ${esc(s.serie || 'sin serie')} (n.º ${s.id}). Use esto solo si el sensor físico es <b>otro</b>: el actual queda en el historial del tag.` : 'Este tag todavía no tiene sensor en el Gestor CT.'}</p>
    <div class="ct-form"><label class="ancho">Sensor<select name="sensor"><option value="">— Registrar un sensor nuevo${s ? ' (con los mismos datos técnicos del actual)' : ''} —</option>
      ${libres.map(x => `<option value="${x.id}">${esc(nombreSensor(x))} · ${esc(x.serie || 'sin serie')} (n.º ${x.id}, libre)</option>`).join('')}</select></label>
    <label class="ancho">Motivo<input name="motivo" maxlength="200" placeholder="${s ? 'Reemplazo por falla, cambio de modelo…' : 'Alta inicial'}"></label></div>`, {
    ok: 'Continuar', alGuardar: async fd => {
      const sid = fd.get('sensor'), motivo = String(fd.get('motivo') || '').trim() || (s ? 'Cambio de sensor' : 'Alta inicial');
      const instalar = async id => { await ct('instalaciones', { json: { tid: t.tid, sensor_id: Number(id), motivo } }); aviso('ok', 'Sensor registrado en el tag.', 3500); mostrarPagina(); };
      if (sid) { await instalar(sid); return; }
      $('dlgCT').close();
      // Sensor nuevo: se proponen los datos técnicos del actual (tipo, R0, hilos, clase, dimensiones); marca, modelo y serie quedan vacíos.
      formSensor(null, r => instalar(r.id), s ? { ...s, fabricante: '', modelo: '', serie: '', notas: '' } : null);
      return false;
    }
  });
}

/* ---------- Página Prueba: franja con lo que se va a probar (← Inicio para cambiar de tag) ---------- */
function pintarFranjaTrabajo() {
  const box = $('franjaTrabajo'); if (!box) return;
  const on = !!estado?.barrido?.activo, t = on ? estado.barrido.trabajo : estado?.trabajo;
  const clave = JSON.stringify([on, t?.tid, t?.sensorId, t?.ficha?.preparada, t?.momento, t?.perfil?.serie]);
  if (box.dataset.clave === clave) return; box.dataset.clave = clave;
  const volver = `<a class="volver" href="#/inicio" title="${on ? 'Volver a Inicio (la prueba sigue)' : 'Para cambiar de tag, vuelva a Inicio'}">← Inicio</a>`;
  if (!t) {
    box.className = 'franja-trabajo vacia';
    box.innerHTML = `${volver}<span><b>No hay un tag preparado.</b> Elija el tag en Inicio y complete la ficha del sensor; después vuelva aquí para probar.</span>`;
    return;
  }
  box.className = 'franja-trabajo';
  const fi = t.ficha;
  box.innerHTML = `${volver}
    <span class="ft-tag"><b class="mono">${t.libre ? 'Prueba libre' : esc(t.tag)}</b>${t.central ? ` · ${esc(t.central)}` : ''}</span>
    <span>${esc(t.perfil?.nombre || '')} · ${t.perfil?.serie ? `serie <b class="mono">${esc(t.perfil.serie)}</b>` : 'sin serie'}${t.momento ? ' · ' + MOMENTO[t.momento] : ''}</span>
    ${t.fueraRonda ? `<span class="pill warn" title="${esc(t.motivoFueraRonda || '')}">Fuera de ronda</span>` : ''}
    ${fi ? `<button type="button" class="pill ok" id="ftVerFicha" title="Ver la ficha del sensor">✔ Ficha ${new Date(fi.preparada).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })} · ${fi.fotos.length} foto${fi.fotos.length === 1 ? '' : 's'}</button>` : '<span class="pill err">Sin ficha</span>'}
    <span class="crece"></span>
    ${on ? '' : `<a href="#/preparar/${t.libre ? 'libre/' + t.sensorId : enc(t.tid)}">Editar la ficha</a>`}`;
  const bv = $('ftVerFicha'); if (bv) bv.onclick = verFichaActual;
}
function verFichaActual() {
  const t = estado?.barrido?.activo ? estado.barrido.trabajo : estado?.trabajo, fi = t?.ficha; if (!fi) return;
  const et = Object.fromEntries(REVISION_VISUAL.map(([k, x]) => [k, x])), op = Object.fromEntries(OPC_REVISION);
  dialogoCT(`Ficha del sensor · ${t.libre ? 'prueba libre' : t.tag}`, `
    <div class="fotos">${fi.fotos.map(x => `<figure><a href="/api/trabajo/fotos/${x.n}" target="_blank" rel="noopener"><img src="/api/trabajo/fotos/${x.n}" alt="Foto ${x.n}"></a></figure>`).join('')}</div>
    <dl class="kv"><dt>Sensor</dt><dd>${esc(t.perfil?.nombre || '')} · ${t.perfil?.serie ? `serie <span class="mono">${esc(t.perfil.serie)}</span>` : 'sin serie'}</dd>
      ${Object.entries(fi.revision).map(([k, x]) => `<dt>${et[k] || k}</dt><dd>${op[x] || x}</dd>`).join('')}
      <dt>Observaciones</dt><dd>${esc(fi.observaciones)}</dd><dt>Guardada</dt><dd>${new Date(fi.preparada).toLocaleString()}</dd></dl>`, { ok: 'Cerrar', alGuardar: () => { } });
}

/* Inicio: recordatorio del tag ya preparado (si lo hay y no hay prueba en curso). */
function trabajoPreparadoHtml() {
  const t = estado?.trabajo; if (!t?.ficha || estado?.barrido?.activo) return '';
  return `<div class="aviso-ok">✔ Tiene preparado <b class="mono">${t.libre ? 'una prueba libre' : esc(t.tag)}</b> (ficha de las ${new Date(t.ficha.preparada).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })}).
    <a class="boton primario" href="#/prueba">Ir a la prueba →</a></div>`;
}

/* ---------- Corregir una prueba ya enviada (28-11-2026) ----------
   La misma pantalla de "Preparar prueba", llena con los datos de la prueba (#/preparar/corregir/ID, desde Mis pruebas).
   Se corrige el tag (toma el sensor instalado en ese tag), los datos del sensor (también en el catálogo) y la ficha; las fotos de la
   prueba no se quitan (son evidencia), solo se agregan. Lo medido no cambia: el servidor guarda una revisión nueva con su motivo.
   No toca el trabajo del pozo: se puede corregir con una prueba en curso. */
async function pintarCorreccion(id) {
  const v = $('pgPreparar'), migas = '<div class="migas"><a href="#/pruebas">← Mis pruebas</a></div>';
  v.innerHTML = `${migas}<p class="nota">Cargando la prueba…</p>`;
  try {
    const d = await ct('pruebas/' + enc(id)), p = d.prueba;
    if (p.estado === 'rechazada') throw new Error('Esta prueba fue rechazada por el ingeniero: no se corrige, hay que repetirla.');
    if ((d.correcciones || []).some(k => k.estado === 'pendiente')) throw new Error('Esta prueba ya tiene una corrección esperando la aprobación del ingeniero.');
    let ficha = {}; try { ficha = JSON.parse(p.ficha_json || '{}') || {}; } catch { }
    const central = p.central || '';
    const [centrales, tags, tg, sen] = await Promise.all([ct('centrales'), central ? ct('tags?central=' + enc(central)) : [], p.tid ? ct('tags/' + enc(p.tid)) : null, ct('sensores/' + p.sensor_id)]);
    prep = { libre: false, tid: p.tid, tag: tg?.tag || { tid: p.tid, tag: p.tag_nombre, central }, sensor: sen.sensor, asig: null, libres: [], fotos: [],
      corr: { p, ficha, central, centrales, tags } };
  } catch (e) { v.innerHTML = `${migas}<div class="tarjeta"><p class="no">${esc(e.message)}</p></div>`; return; }
  const f = prep.corr.ficha;
  pintarFormPreparar({ revision: f.revision || {}, observaciones: f.observaciones || '', serieOk: !!f.serie_confirmada, dimOk: !!f.dimensiones_confirmadas,
    sensorCambio: f.sensor_cambiado == null ? '' : f.sensor_cambiado ? 'cambiado' : 'mismo' });
}
// Otro tag: la prueba tomará el sensor instalado en ese tag (lo mismo que hará el servidor al corregir).
async function elegirTagCorreccion(tid) {
  const pv = leerFormFicha();
  if (!tid) { prep.tid = null; pintarFormPreparar(pv); return; }
  const d = await ct('tags/' + enc(tid)), act = d.instalaciones.find(i => !i.hasta);
  if (!act) { aviso('warn', `El tag ${d.tag.tag} no tiene un sensor instalado: regístrelo primero en el tag (página Tags).`, 8000); $('pcTag').value = prep.tid || ''; return; }
  prep.tid = tid; prep.tag = d.tag;
  prep.sensor = tid === prep.corr.p.tid ? (await ct('sensores/' + prep.corr.p.sensor_id)).sensor : (await ct('sensores/' + act.sensor_id)).sensor;
  pintarFormPreparar(pv);
}
async function enviarCorreccion() {
  const fa = faltantesFicha();
  if (fa.length) { actualizarFaltan(); $('ppFaltan').scrollIntoView({ block: 'center', behavior: 'smooth' }); aviso('warn', 'Falta: ' + fa[0] + (fa.length > 1 ? ` (y ${fa.length - 1} más)` : '') + '.'); return; }
  const btn = $('ppListo'); btn.disabled = true; btn.textContent = 'Enviando…';
  try {
    const p = prep.corr.p, f0 = prep.corr.ficha, d = leerFormFicha(), cuerpo = { motivo: d.motivoCorr.trim() };
    // 1) Datos del sensor corregidos: se actualizan en el catálogo y la prueba toma esa versión (y su clase).
    const o = leerSensorForm(), s = prep.sensor;
    if (CAMPOS_EDITABLES().some(k => String(o[k] ?? '') !== String(s[k] ?? ''))) {
      prep.sensor = await ct('sensores/' + s.id, { method: 'PUT', json: { ...s, ...o } });
      cuerpo.actualizar_sensor = true;
    }
    // 2) Tag, observaciones del informe y ficha: solo lo que cambió.
    if (prep.tid !== p.tid) cuerpo.tid = prep.tid;
    const notas = (d.notasCorr || '').trim(); if (notas !== (p.notas || '')) cuerpo.notas = notas;
    const fi = {}, rev = {};
    if (d.observaciones.trim() !== (f0.observaciones || '')) fi.observaciones = d.observaciones.trim();
    for (const [k] of REVISION_VISUAL) if (d.revision[k] && d.revision[k] !== f0.revision?.[k]) rev[k] = d.revision[k];
    if (Object.keys(rev).length) fi.revision = rev;
    if (d.serieOk != null && d.serieOk !== !!f0.serie_confirmada) fi.serie_confirmada = d.serieOk;
    if (d.dimOk !== !!f0.dimensiones_confirmadas) fi.dimensiones_confirmadas = d.dimOk;
    const sc = d.sensorCambio ? d.sensorCambio === 'cambiado' : null; if (sc !== null && sc !== f0.sensor_cambiado) fi.sensor_cambiado = sc;
    if (Object.keys(fi).length) cuerpo.ficha = fi;
    if (prep.fotos.length) cuerpo.fotos = prep.fotos.map(u => ({ datos: u }));
    if (Object.keys(cuerpo).length === 1) { aviso('warn', 'No cambió nada: corrija algún dato antes de enviar.'); return; }
    const r = await enviarCorreccionCT(p.id, cuerpo, $('pcTag')?.selectedOptions[0]?.textContent.split(' · ')[0]);
    if (r === false) return;
    aviso('ok', r.estado === 'pendiente' ? '✓ Corrección enviada: espera la aprobación del ingeniero.' : r.pruebas > 1 ? '✓ Pruebas intercambiadas y corregidas.' : '✓ Prueba corregida.', 7000);
    pedirRevision(0);
    irA('#/pruebas');
  } catch (e) { aviso('error', e.message, 9000); }
  finally { btn.disabled = false; btn.textContent = 'Enviar corrección'; }
}
