/* TRAZA Estación · datos de la prueba de presión que se pueden ajustar desde «Preparar» (10-12-2026):
   - los datos del sensor del tag (28-12-2026: ya no hay catálogo de sensores; «Actualizar datos del sensor» pide el motivo y queda en el
     historial del sensor del tag; docs/PLAN_SENSORES_EN_TAG.md);
   - los puntos de prueba del tag (una plantilla de Gestor CP o puntos escritos a mano, en bar o en % del rango).
   Todo se guarda en TRAZA (Gestor CP) a través del portal (/api/cp/…), con la cuenta de Windows del técnico. */
'use strict';
const cp = (ruta, opc) => api('/api/cp/' + ruta, opc);
const selCp = (nombre, opciones, valor) => `<select name="${nombre}">${opciones.map(([v, t]) => `<option value="${esc(v)}" ${String(v) === String(valor ?? '') ? 'selected' : ''}>${esc(t)}</option>`).join('')}</select>`;
const sensorCpTxt = s => [s.marca, s.modelo].filter(Boolean).join(' ') || 'Sin marca ni modelo';

/* Campos del sensor de presión (mismos que Gestor CP). Se usan en «Actualizar datos del sensor» y en la prueba libre (fase 3). */
function camposSensorCpHtml(s, tipo) {
  const tr = tipo === 'transmisor', v = k => s?.[k] ?? '';
  const campo = (k, et, req, extra = '') => `<label class="${req ? 'obligatorio' : ''}">${esc(et)}${req ? ' *' : ''}<input name="${k}" value="${esc(v(k))}" ${extra}></label>`;
  const n = 'inputmode="decimal"';
  return `<fieldset><legend>Identificación</legend>${campo('marca', 'Marca')}${campo('modelo', 'Modelo')}${campo('serie', 'Serie')}</fieldset>
      ${tr ? `<fieldset><legend>Transmisor (de la placa y la hoja técnica)</legend>
        ${campo('rango_min', 'Rango técnico mínimo (bar)', true, n)}${campo('rango_max', 'Rango técnico máximo (bar)', true, n)}
        ${campo('exactitud_pct', 'Exactitud (% del alcance)', false, n)}${campo('tolerancia_pct', 'Tolerancia de la prueba (%)', false, n + ' placeholder="vacía = la exactitud"')}
        <label class="ancho" style="flex-direction:row;align-items:center;gap:6px"><input type="checkbox" name="lazo_754" ${s?.lazo_754 === 0 || s?.lazo_754 === false ? '' : 'checked'}> El 754 alimenta el lazo (24 V). Desmárquelo si el transmisor tiene su propia fuente: el 754 solo mide los mA.</label></fieldset>`
      : `<fieldset><legend>Presostato</legend>
        ${campo('punto_disparo', 'Punto de disparo (bar)', true, n)}
        <label>Dispara${selCp('sube', [['true', 'subiendo'], ['false', 'bajando']], s?.sube === 0 ? 'false' : 'true')}</label>
        <label>Contacto${selCp('normal_cerrado', [['', '—'], ['true', 'Normalmente cerrado'], ['false', 'Normalmente abierto']], s?.normal_cerrado == null ? '' : String(s.normal_cerrado === 1))}</label>
        ${campo('tolerancia_disparo', 'Tolerancia del disparo (± bar)', false, n)}${campo('banda_min', 'Banda muerta mínima (bar)', false, n)}${campo('banda_max', 'Banda muerta máxima (bar)', false, n)}</fieldset>`}
      <fieldset><legend>Rango de operación (donde trabaja en el sistema; solo se registra, la prueba usa el rango técnico)</legend>
        ${campo('operacion_min', 'Operación mínima (bar)', false, n)}${campo('operacion_max', 'Operación máxima (bar)', false, n)}</fieldset>
      <label class="ancho" style="flex-direction:row;align-items:center;gap:6px"><input type="checkbox" name="ajustable" ${s?.ajustable === 1 ? 'checked' : ''}> Ajustable (la prueba es as-found y, si se ajusta, as-left)</label>
      <label class="ancho">Notas<textarea name="notas" maxlength="1000">${esc(v('notas'))}</textarea></label>`;
}
function leerSensorCp(fd, tipo, s) {
  const tr = tipo === 'transmisor';
  const t = k => String(fd.get(k) ?? '').trim(), x = k => { const r = num(t(k)); if (Number.isNaN(r)) throw new Error('Hay un número mal escrito.'); return r; };
  const cuerpo = { tipo, marca: t('marca'), modelo: t('modelo'), serie: t('serie'), ajustable: fd.get('ajustable') === 'on', notas: t('notas'), hart: s?.hart === 1 || s?.hart === true, lazo_754: null };
  Object.assign(cuerpo, { operacion_min: x('operacion_min'), operacion_max: x('operacion_max') });
  if (tr) Object.assign(cuerpo, { rango_min: x('rango_min'), rango_max: x('rango_max'), exactitud_pct: x('exactitud_pct'), tolerancia_pct: x('tolerancia_pct'), lazo_754: fd.get('lazo_754') === 'on' });
  else Object.assign(cuerpo, { punto_disparo: x('punto_disparo'), sube: t('sube') === 'true', normal_cerrado: t('normal_cerrado') === '' ? null : t('normal_cerrado') === 'true',
    tolerancia_disparo: x('tolerancia_disparo'), banda_min: x('banda_min'), banda_max: x('banda_max') });
  return cuerpo;
}
/* Datos del sensor del tag (mismos campos que Gestor CP). Si el tag ya los tiene, el cambio pide el motivo. */
function formSensorCp(s, cfg, despues) {
  const tipo = s?.tipo || cfg.tipo, tr = tipo === 'transmisor';
  dialogo(s ? `Actualizar datos del sensor · ${cfg.tag}` : `Datos del ${tr ? 'transmisor' : 'presostato'} · ${cfg.tag}`, `<div class="sub" style="margin-bottom:8px">Los datos quedan en el tag, en TRAZA (Gestor CP). Marca, modelo y serie son opcionales.</div>
    <div class="campos-sensor">
      ${s ? camposMotivoHtml() : ''}
      ${camposSensorCpHtml(s, tipo)}</div>`, {
    ok: s ? 'Guardar cambios' : 'Registrar datos del sensor', ancho: '760px',
    alAbrir: reglasMotivo,
    alAceptar: async (fd) => {
      const cuerpo = leerSensorCp(fd, tipo, s), t = k => String(fd.get(k) ?? '').trim();
      const r = await cp(`tags/${enc(cfg.tid)}/sensor`, { method: 'PUT', json: { sensor: cuerpo, motivo: fd.get('motivo') || null, comentario: t('comentario') || null } });
      toast(s ? 'Datos del sensor actualizados en TRAZA.' : 'Datos del sensor registrados en TRAZA.');
      await despues?.(r);
    }
  });
}

/* Puntos de prueba del tag (transmisores): plantilla o manual. Se guardan como fracciones del rango, igual que en Gestor CP. */
async function puntosCp(cfg, despues) {
  const s = cfg.sensor || {}, plantillas = (await cp('plantillas').catch(() => [])).filter(x => x.activo === 1);
  const hayRango = s.rango_min != null && s.rango_max != null && s.rango_max > s.rango_min, alc = hayRango ? s.rango_max - s.rango_min : null;
  const manual = cfg.plantilla && cfg.plantilla.id == null ? cfg.plantilla.puntos : null;
  let subida = manual, espejo = false;
  if (manual && manual.length >= 3 && manual.length % 2 === 1) {
    const m = (manual.length - 1) / 2, a = manual.slice(0, m + 1);
    if (a.every((x, i) => i === 0 || x > a[i - 1]) && manual.slice(m).every((x, i) => Math.abs(x - a[m - i]) < 1e-9)) { subida = a; espejo = true; }
  }
  const uIni = hayRango ? 'bar' : 'pct';
  const aTexto = (fr, u) => (fr || []).map(x => u === 'bar' ? +(s.rango_min + x * alc).toFixed(4) : +(x * 100).toFixed(2)).join(' ');
  let f, unidad = uIni;
  const calcular = () => {
    const txt = f.v.value.trim();
    if (!txt) return { error: 'Escriba los puntos.' };
    const vals = txt.split(/[\s;→]+/).filter(Boolean).map(x => Number(x.replace(',', '.')));
    if (vals.some(x => !isFinite(x))) return { error: 'Hay un valor que no es un número. Sepárelos con espacios.' };
    let fr = vals.map(x => unidad === 'bar' ? (x - s.rango_min) / alc : x / 100).map(x => Math.abs(x) < 1e-9 ? 0 : Math.abs(x - 1) < 1e-9 ? 1 : x);
    if (fr.some(x => x < 0 || x > 1)) return { error: `Hay puntos fuera del rango de placa (${unidad === 'bar' ? rangoTxt(s.rango_min, s.rango_max) : '0 a 100 %'}).` };
    if (f.espejo.checked) fr = fr.concat(fr.slice(0, -1).reverse());
    if (fr.length < 2 || fr.length > 21) return { error: `Quedan ${fr.length} puntos: tienen que ser de 2 a 21.` };
    return { fr };
  };
  const vista = () => {
    $('#pManual').hidden = f.p.value !== 'manual';
    const r = calcular(), el = $('#pVista');
    el.className = 'aviso' + (r.error ? '' : ' ok');
    el.textContent = r.error || `${r.fr.length} puntos: ${r.fr.map(x => +(x * 100).toFixed(1)).join(' → ')} %` + (hayRango ? ` · ${r.fr.map(x => +(s.rango_min + x * alc).toFixed(3)).join(' → ')} bar` : '');
  };
  dialogo(`Puntos de prueba de ${cfg.tag}`, `
    <label>Puntos</label>${selCp('p', [['', 'La plantilla por defecto'], ...plantillas.map(x => [x.id, `${x.nombre} (${x.puntos.map(y => +(y * 100).toFixed(1)).join('-')} %)`]),
      ['manual', 'Manual: escribir los puntos de este tag']], manual ? 'manual' : cfg.plantilla?.id && !plantillas.find(x => x.id === cfg.plantilla.id)?.por_defecto ? cfg.plantilla.id : '')}
    <div id="pManual">
      <label>Unidad</label>${selCp('u', [...(hayRango ? [['bar', `bar (rango de placa ${rangoTxt(s.rango_min, s.rango_max)})`]] : []), ['pct', '% del rango de placa']], uIni)}
      <label>Puntos, en el orden de la prueba</label><input type="text" name="v" autocomplete="off" placeholder="${hayRango ? 'Ejemplo: 0 4 8 12' : 'Ejemplo: 0 25 50 75 100'}" value="${esc(aTexto(subida, uIni))}">
      <label style="color:inherit;font-size:14px"><input type="checkbox" name="espejo" ${!manual || espejo ? 'checked' : ''}> Volver bajando por los mismos puntos</label>
      <div class="sub">Sepárelos con espacios. Decimales con punto o coma (2,5). De 2 a 21 puntos en total, dentro del rango de placa.</div>
      <div class="aviso" id="pVista" style="margin-top:8px"></div>
    </div>
    <div class="sub" style="margin-top:8px">Queda guardado en TRAZA para este tag: las próximas pruebas usan los mismos puntos.</div>`, {
    ok: 'Guardar', ancho: '640px',
    alAbrir: fo => {
      f = fo;
      f.u.onchange = () => { const r = calcular(); if (!r.error) f.v.value = aTexto(f.espejo.checked ? r.fr.slice(0, Math.floor(r.fr.length / 2) + 1) : r.fr, f.u.value); unidad = f.u.value; vista(); };
      f.p.onchange = f.v.oninput = f.espejo.onchange = vista;
      vista();
    },
    alAceptar: async fd => {
      if (fd.get('p') === 'manual') { const r = calcular(); if (r.error) throw new Error(r.error); await cp(`tags/${encodeURIComponent(cfg.tid)}/plantilla`, { method: 'PUT', json: { puntos: r.fr } }); }
      else await cp(`tags/${encodeURIComponent(cfg.tid)}/plantilla`, { method: 'PUT', json: { plantilla_id: fd.get('p') ? Number(fd.get('p')) : null } });
      toast('Puntos guardados en TRAZA.'); await despues?.();
    }
  });
}
