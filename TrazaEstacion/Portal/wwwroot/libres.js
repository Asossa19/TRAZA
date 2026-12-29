/* TRAZA Estación · pruebas libres (fase 3 del plan «sensores en el tag», 28-12-2026; docs/PLAN_SENSORES_EN_TAG.md).
   - «Prueba libre (sensor sin tag)…» (Inicio y Mis pruebas): elegir el banco. Temperatura: #/temperatura/preparar/libre (temperatura.js).
     Presión: #/presion/libre (aquí): datos del sensor, puntos, ficha y patrones; la tarea del 754 se llama LIBRE-<número>.
   - La prueba queda SOLO en esta PC, «sin asociar», con su número PL-0001…, hasta que el técnico la asocia a un tag (necesita TRAZA).
   - «Pruebas libres sin asociar» en Mis pruebas: asociar, quitar la asociación (mientras no se envió), etiqueta y eliminar (doble confirmación). */
'use strict';

function pruebaLibre() {
  dialogo('Prueba libre (sensor sin tag)', `<div class="sub">Para un sensor que todavía no tiene tag (repuesto, sensor nuevo). La prueba queda guardada <b>solo en esta PC</b>,
      con un número propio (PL-0001…), hasta que la asocie a un tag desde «Mis pruebas». Al asociarla, los datos del sensor pasan a ser los del tag
      y la prueba se envía a TRAZA como una prueba normal de ese tag.</div>
    <div class="rejilla" style="margin-top:12px">
      <div class="tarjeta" id="plTemp" role="button" tabindex="0"><div class="t-cab"><h3>${icono('temperatura')} Temperatura</h3></div><div class="sub">Pozo Fluke 9143 · RTD (Pt100 / Pt1000)</div></div>
      <div class="tarjeta" id="plPres" role="button" tabindex="0"><div class="t-cab"><h3>${icono('presion')} Presión</h3></div><div class="sub">Fluke 754 · transmisor o presostato</div></div></div>`, {
    ok: null, alAbrir: () => {
      const ir = h => { $('#dlg').close(); irA(h); };
      $('#plTemp').onclick = () => ir('#/temperatura/preparar/libre');
      $('#plPres').onclick = () => ir('#/presion/libre');
    }
  });
}

/* ================= Preparar una prueba libre de presión ================= */
async function vPresionLibre(v) {
  const clave = 'traza-libre-presion';
  let b = {}; try { b = JSON.parse(localStorage.getItem(clave) || '{}'); if (Date.now() - (b.t || 0) > 7 * 864e5) b = {}; } catch { b = {}; }
  const [plantillas, patrones, ag] = await Promise.all([cp('plantillas').then(l => l.filter(x => x.activo === 1)).catch(() => []), cp('patrones').catch(() => []), api('/api/754/estado').catch(() => ({}))]);
  const serie754 = ag.estado?.instrumento?.serie, activos = patrones.filter(x => x.activo === 1);
  let tipo = b.tipo || 'transmisor';
  const fotos = [];
  v.innerHTML = `<div class="panel"><div class="cabecera"><div><h2>Prueba libre de presión (sensor sin tag)</h2>
      <div class="sub">La prueba queda solo en esta PC, con su número PL, hasta que la asocie a un tag desde «Mis pruebas». La tarea del 754 se llama LIBRE-&lt;número&gt;.</div></div>
      ${volverAnterior('#/pruebas', 'Mis pruebas')}</div></div>
    <form id="fLib" class="panel" novalidate>
      <h3>1. Prueba libre</h3>
      <label class="obligatorio">Descripción *</label><input type="text" name="desc" maxlength="200" value="${esc(b.desc || '')}" placeholder="Por ejemplo: transmisor de repuesto, bodega CHDJ, caja 3">
      <div class="sub">Para reconocerla después (dónde está el sensor, para qué es).</div>
      <h3>2. Datos del sensor</h3>
      <label>Tipo</label>${selCp('tipo', [['transmisor', 'Transmisor 4-20 mA'], ['presostato', 'Presostato']], tipo)}
      <div class="campos-sensor" id="libCampos"></div>
      <div id="libPuntos"></div>
      <h3>3. Ficha del sensor</h3>
      <label>Observaciones (estado físico, conexión, rosca, daños)</label>
      <div class="fila"><textarea name="obs" maxlength="2000" style="flex:1">${esc(b.obs || '')}</textarea><button type="button" id="libSinObs">Sin observaciones</button></div>
      <label style="margin-top:8px">Fotos (de 1 a 3)</label>
      <div class="fotos" id="libFotos"></div>
      <div class="fila" style="margin-top:6px"><input type="file" id="libArch" accept="image/*" capture="environment" multiple hidden><button type="button" onclick="$('#libArch').click()">Agregar foto…</button></div>
      <h3>4. Patrones</h3>
      ${activos.length ? activos.map(x => `<label style="color:inherit;font-size:14px"><input type="checkbox" name="pat" value="${x.id}" ${x.estado === 'vencido' ? 'data-vencido="1"' : ''} ${serie754 && x.serie === serie754 ? 'checked' : ''}>
          ${patronTxt(x)} ${x.estado === 'vencido' ? chip('vencido', 'Vencido ' + fDia(x.vence)) : x.estado === 'por_vencer' ? chip('por_vencer', 'Vence ' + fDia(x.vence)) : ''}</label>`).join('')
        : '<div class="aviso">Gestor CP no tiene patrones registrados (o no hay conexión con TRAZA).</div>'}
      <h3>5. Modo</h3>
      <label style="color:inherit;font-size:14px"><input type="checkbox" name="simulada"> Práctica (simulada): no se escribe en el 754 y la prueba no se aprueba</label>
      <div class="msg-error" id="libErr"></div>
      <div class="acciones"><button type="button" id="libBorrar">Borrar borrador</button><button class="primario">Crear trabajo libre</button></div>
    </form>`;
  const f = $('#fLib');
  const pintarCampos = () => {
    $('#libCampos').innerHTML = camposSensorCpHtml(b.sensor?.tipo === tipo ? b.sensor : null, tipo);
    $('#libPuntos').innerHTML = tipo === 'transmisor' ? `<label>Puntos de prueba</label>${selCp('plantilla', [...plantillas.map(x => [x.id, `${x.nombre} (${x.puntos.map(y => +(y * 100).toFixed(1)).join('-')} %)${x.por_defecto ? ' · por defecto' : ''}`]), ['manual', 'Manual: escribir los puntos (% del rango)']],
        b.plantilla ?? plantillas.find(x => x.por_defecto)?.id ?? '')}
      <div id="libManual" hidden><input type="text" name="puntos" value="${esc(b.puntos || '0 25 50 75 100 75 50 25 0')}" placeholder="0 25 50 75 100"><div class="sub">En % del rango de placa, separados por espacios, en el orden de la prueba (de 2 a 21).</div></div>` : '';
    const sel = f.plantilla; if (sel) { const ap = () => { $('#libManual').hidden = sel.value !== 'manual'; }; sel.onchange = ap; ap(); }
  };
  pintarCampos();
  f.tipo.onchange = () => { guardar(); tipo = f.tipo.value; pintarCampos(); };
  const leerSensor = () => { try { return leerSensorCp(new FormData(f), tipo, null); } catch { return null; } };
  const guardar = () => { b = { ...b, t: Date.now(), tipo, desc: f.desc.value, obs: f.obs.value, sensor: leerSensor() || b.sensor, plantilla: f.plantilla?.value, puntos: f.puntos?.value }; try { localStorage.setItem(clave, JSON.stringify(b)); } catch { } };
  f.oninput = f.onchange = () => guardar();
  $('#libSinObs').onclick = () => { f.obs.value = 'Sin observaciones'; guardar(); };
  $('#libBorrar').onclick = () => { localStorage.removeItem(clave); navegar(); };
  const pintarFotos = () => { $('#libFotos').innerHTML = fotos.map((d, i) => `<figure><img src="${d}" alt="Foto ${i + 1}"><button type="button" class="chico" data-i="${i}">✕</button></figure>`).join('') || '<div class="sub">Sin fotos.</div>'; };
  $('#libFotos').onclick = e => { const x = e.target.closest('button'); if (x) { fotos.splice(+x.dataset.i, 1); pintarFotos(); } };
  $('#libArch').onchange = async e => {
    for (const a of e.target.files) { if (fotos.length >= 3) { toast('Máximo 3 fotos.', true); break; } try { fotos.push(await reducirFoto(a)); } catch { toast('No se pudo leer la imagen.', true); } }
    e.target.value = ''; pintarFotos();
  };
  pintarFotos();
  f.onsubmit = async ev => {
    ev.preventDefault(); $('#libErr').textContent = '';
    const err = m => { $('#libErr').textContent = m; };
    if (f.desc.value.trim().length < 3) return err('Escriba la descripción de la prueba libre.');
    let sensor; try { sensor = leerSensorCp(new FormData(f), tipo, null); } catch (e) { return err(e.message); }
    let plantillaId = null, puntos = null;
    if (tipo === 'transmisor') {
      if (f.plantilla.value === 'manual') {
        const vals = f.puntos.value.trim().split(/[\s;]+/).filter(Boolean).map(x => Number(x.replace(',', '.')));
        if (vals.some(x => !isFinite(x) || x < 0 || x > 100)) return err('Los puntos manuales van en % del rango (de 0 a 100), separados por espacios.');
        if (vals.length < 2 || vals.length > 21) return err('Los puntos manuales son de 2 a 21.');
        puntos = vals.map(x => x / 100);
      } else plantillaId = f.plantilla.value ? Number(f.plantilla.value) : null;
    }
    const sim = f.simulada.checked, pats = [...f.querySelectorAll('input[name=pat]:checked')];
    if (!sim && pats.some(x => x.dataset.vencido)) return err('Hay un patrón vencido elegido: no sirve para una prueba real.');
    if (!sim && !pats.length && !confirm('No eligió ningún patrón. La prueba quedará sin trazabilidad al 754 y al módulo. ¿Continuar?')) return;
    const bt = ev.submitter; if (bt) bt.disabled = true;
    try {
      const t = await api('/api/presion/libre', { json: { descripcion: f.desc.value.trim(), sensor, plantillaId, puntos, simulada: sim, patrones: pats.map(x => Number(x.value)),
        ficha: { observaciones: f.obs.value.trim(), fotos: fotos.map(d => ({ mime: 'image/jpeg', datos: d })) } } });
      localStorage.removeItem(clave);
      toast(`Prueba libre ${t.numeroLibre} preparada (tarea ${t.clave754}). Cárguela al 754 desde el banco.`);
      irA('#/banco');
    } catch (e) { err(e.message); }
    finally { if (bt) bt.disabled = false; }
  };
}

/* ================= «Pruebas libres sin asociar» (Mis pruebas) ================= */
const BANCO_TXT = { presion: 'Presión', temperatura: 'Temperatura' };
async function panelLibres(cont) {
  let l = []; try { l = await api('/api/libres'); } catch { }
  if (!cont?.isConnected) return;
  if (!l.length) { cont.innerHTML = ''; return; }
  cont.innerHTML = `<div class="panel tabla"><div class="cab-tabla"><h2>Pruebas libres sin asociar</h2><span class="sub">${l.filter(x => !x.asociada).length} sin asociar${l.some(x => x.asociada) ? ` · ${l.filter(x => x.asociada).length} asociada(s) sin enviar` : ''}</span></div>
    <div class="sub" style="padding:0 12px 6px">Están solo en esta PC: no llegan a TRAZA hasta asociarlas a un tag. Si la PC se daña antes, se pierden.</div>
    <table><thead><tr><th>N.º</th><th>Banco</th><th>Descripción y sensor</th><th>Fecha</th><th>Pruebas</th><th>Tag</th><th></th></tr></thead><tbody>
    ${l.map(x => `<tr><td><b>${esc(x.numero)}</b>${x.simulada ? ' ' + chip('sim', 'Práctica') : ''}</td><td>${esc(BANCO_TXT[x.banco] || x.banco)}</td>
      <td>${esc(x.descripcion || '')}<div class="sub">${esc(x.sensor || '')}</div></td><td>${fFecha(x.inicio)}</td>
      <td>${x.pruebas.map(p => `<a href="#/prueba/${p.id}">${esc(FASE[p.fase] || MOMENTO?.[p.fase] || p.fase)}</a> ${chipRes(p.resultado)}${p.error ? `<div class="sub mal-txt">${esc(p.error)}</div>` : ''}`).join('<br>')}</td>
      <td>${x.asociada ? `<b>${esc(x.tag)}</b><div class="sub">asociada, sin enviar</div>` : '<span class="sub">sin asociar</span>'}</td>
      <td style="text-align:right;white-space:nowrap">${x.asociada ? `<button class="chico" data-quitar="${esc(x.numero)}">Quitar asociación</button>`
        : `<button class="chico primario" data-asociar="${esc(x.numero)}" data-banco="${esc(x.banco)}">Asociar a un tag…</button>`}
        <button class="chico" data-etq="${esc(x.pruebas[0].id)}" title="Imprimir la etiqueta con su número PL">🏷</button>
        <button class="chico peligro" data-elim="${esc(x.numero)}">Eliminar…</button></td></tr>`).join('')}</tbody></table></div>`;
  cont.onclick = ev => {
    const bt = ev.target.closest('button'); if (!bt) return;
    if (bt.dataset.asociar) asociarLibre(bt.dataset.asociar, bt.dataset.banco, navegar);
    else if (bt.dataset.quitar) quitarAsociacion(bt.dataset.quitar, navegar);
    else if (bt.dataset.elim) eliminarLibre(bt.dataset.elim, navegar);
    else if (bt.dataset.etq) etiqueta(bt.dataset.etq);
  };
}

/* Asociar: elegir el tag (búsqueda en TRAZA), la Estación revisa las reglas y, si ese día el tag no estaba en una ronda, pide el motivo. */
function asociarLibre(numero, banco, despues) {
  const mod = banco === 'temperatura' ? 'ct' : 'cp';
  let elegido = null, consulta = null, h = null;
  dialogo(`Asociar la prueba libre ${numero} a un tag`, `<div class="sub">Los datos del sensor de la prueba pasan a ser los datos del sensor del tag (queda en su historial)
      y la prueba queda como una prueba normal de ese tag, lista para revisar y enviar.</div>
    <label>Buscar el tag (${esc(BANCO_TXT[banco] || banco)})</label><input type="search" name="q" autocomplete="off" placeholder="Nombre del tag, ID o descripción">
    <div id="asLista" class="lista-elegir" style="max-height:220px;overflow:auto;margin-top:6px"></div>
    <div id="asRes" style="margin-top:8px"></div>`, {
    ok: 'Asociar', ancho: '720px',
    alAbrir: f => {
      const buscar = async () => {
        const q = f.q.value.trim(); if (q.length < 2) { $('#asLista').innerHTML = '<div class="sub">Escriba al menos 2 letras.</div>'; return; }
        try {
          const ts = (await api(`/api/${mod}/tags?q=${enc(q)}`)).slice(0, 30);
          $('#asLista').innerHTML = ts.length ? ts.map(t => `<label class="opcion" style="display:block"><input type="radio" name="tid" value="${esc(t.tid)}"> <b>${esc(t.tag)}</b>
            <span class="sub">${esc(t.tid)} · ${esc(t.central || '')} · ${esc(t.descripcion || '')}</span></label>`).join('') : '<div class="sub">Ningún tag coincide.</div>';
        } catch (e) { $('#asLista').innerHTML = `<div class="aviso mal">${esc(e.message)}</div>`; }
      };
      f.q.oninput = () => { clearTimeout(h); h = setTimeout(buscar, 300); };
      $('#asLista').onchange = async ev => {
        if (ev.target.name !== 'tid') return;
        elegido = ev.target.value; consulta = null; $('#asRes').innerHTML = '<div class="sub">Revisando en TRAZA…</div>';
        try {
          consulta = await api(`/api/libres/${enc(numero)}/consultar?tid=${enc(elegido)}`);
          $('#asRes').innerHTML = consulta.puede
            ? `<div class="aviso ok">✔ Se puede asociar a <b>${esc(consulta.tag)}</b> (${esc(consulta.central || '')}).${consulta.ronda ? ` Cuenta para la ronda <b>${esc(consulta.ronda)}</b>.` : ''}</div>
               ${consulta.pide_motivo ? `<div class="aviso">El ${fDia(consulta.inicio)} el tag no estaba en una ronda suya: la prueba queda <b>fuera de ronda</b>.</div>
               <label>Motivo *</label><input type="text" name="motivo" maxlength="500" placeholder="Sensor nuevo instalado por falla, pedido de operación…">` : ''}`
            : `<div class="aviso mal"><b>No se puede asociar a ${esc(consulta.tag || elegido)}:</b><ul>${consulta.bloqueos.map(x => `<li>${esc(x)}</li>`).join('')}</ul></div>`;
        } catch (e) { $('#asRes').innerHTML = `<div class="aviso mal">${esc(e.message)}</div>`; }
      };
    },
    alAceptar: async fd => {
      if (!elegido) throw new Error('Elija el tag.');
      if (!consulta?.puede) throw new Error('Ese tag no se puede asociar (vea el aviso).');
      const r = await api(`/api/libres/${enc(numero)}/asociar`, { json: { tid: elegido, motivoFueraRonda: fd.get('motivo') || null } });
      toast(`Prueba libre ${numero} asociada a ${r.tag}. Revísela y envíela a TRAZA.`);
      await despues?.();
    }
  });
}
function quitarAsociacion(numero, despues) {
  dialogo(`Quitar la asociación de ${numero}`, '<div class="sub">La prueba vuelve a quedar sin tag (solo en esta PC). Como todavía no se envió, TRAZA no se entera.</div>', {
    ok: 'Quitar asociación', alAceptar: async () => { await api(`/api/libres/${enc(numero)}/desasociar`, { method: 'POST' }); toast('Asociación quitada.'); await despues?.(); }
  });
}
/* Eliminar: doble confirmación (este diálogo y escribir el número). No queda nada en esta PC. */
function eliminarLibre(numero, despues) {
  dialogo(`Eliminar la prueba libre ${numero}`, `<div class="aviso mal"><b>Se borra de esta PC y no se puede recuperar.</b> Nunca llegó a TRAZA, así que no queda ningún registro.</div>
    <label>Para confirmar, escriba el número <b>${esc(numero)}</b></label><input type="text" name="conf" autocomplete="off">`, {
    ok: 'Eliminar', alAceptar: async fd => {
      if (String(fd.get('conf') || '').trim().toUpperCase() !== numero.toUpperCase()) throw new Error(`Escriba ${numero} para confirmar.`);
      if (!confirm(`¿Eliminar definitivamente la prueba libre ${numero}?`)) throw new Error('No se eliminó.');
      await api(`/api/libres/${enc(numero)}/eliminar`, { json: { confirmacion: numero } });
      toast(`Prueba libre ${numero} eliminada.`);
      if (location.hash.startsWith('#/prueba/')) irA('#/pruebas'); else await despues?.();
    }
  });
}
/* Caja de la prueba (presión o temperatura) cuando es una libre sin enviar: qué es y sus acciones. */
function cajaLibre(e) {
  if (!e.numeroLibre || !['sin_asociar', 'sin_enviar', 'rechazada'].includes(e.estado)) return '';
  const sin = e.estado === 'sin_asociar';
  setTimeout(() => {
    $('#lbAsociar')?.addEventListener('click', () => asociarLibre(e.numeroLibre, e.banco, navegar));
    $('#lbQuitar')?.addEventListener('click', () => quitarAsociacion(e.numeroLibre, navegar));
    $('#lbElim')?.addEventListener('click', () => eliminarLibre(e.numeroLibre, navegar));
  });
  return `<div class="aviso ${sin ? '' : 'info'}" style="margin:8px 0"><b>Prueba libre ${esc(e.numeroLibre)}</b> · ${esc(e.descripcionLibre || '')}
    <div class="sub">${sin ? 'Está solo en esta PC, sin tag. Asóciela a un tag para poder enviarla a TRAZA.' : `Asociada a <b>${esc(e.tag)}</b>: al enviarla, sus datos del sensor pasan a ser los del tag.`}</div>
    <div class="fila" style="margin-top:6px">${sin ? '<button type="button" class="primario" id="lbAsociar">Asociar a un tag…</button>' : '<button type="button" id="lbQuitar">Quitar asociación</button>'}
      <button type="button" class="peligro" id="lbElim">Eliminar…</button></div></div>`;
}

RUTAS.push([/^#\/presion\/libre$/, vPresionLibre]);
