/* TRAZA Estación · datos de la prueba de presión que se pueden ajustar desde «Preparar» (10-12-2026):
   - el sensor instalado en el tag (editar sus datos de placa, o cambiarlo por otro libre o uno nuevo);
   - los puntos de prueba del tag (una plantilla de Gestor CP o puntos escritos a mano, en bar o en % del rango).
   Todo se guarda en TRAZA (Gestor CP) a través del portal (/api/cp/…), con la cuenta de Windows del técnico. */
'use strict';
const cp = (ruta, opc) => api('/api/cp/' + ruta, opc);
const selCp = (nombre, opciones, valor) => `<select name="${nombre}">${opciones.map(([v, t]) => `<option value="${esc(v)}" ${String(v) === String(valor ?? '') ? 'selected' : ''}>${esc(t)}</option>`).join('')}</select>`;
const sensorCpTxt = s => [s.marca, s.modelo].filter(Boolean).join(' ') || 'Sensor n.º ' + s.id;

/* Alta o edición de un sensor de presión (mismos campos que Gestor CP). tipo: el que espera el tag. */
function formSensorCp(s, tipo, despues) {
  const tr = (s?.tipo || tipo) === 'transmisor', v = k => s?.[k] ?? '';
  const campo = (k, et, req, extra = '') => `<label class="${req ? 'obligatorio' : ''}">${esc(et)}${req ? ' *' : ''}<input name="${k}" value="${esc(v(k))}" ${extra}></label>`;
  const n = 'inputmode="decimal"';
  dialogo(s ? `Editar datos del sensor n.º ${s.id}` : `Registrar ${tr ? 'transmisor' : 'presostato'}`, `<div class="sub" style="margin-bottom:8px">Los datos quedan en TRAZA (Gestor CP). Marca, modelo y serie son opcionales.</div>
    <div class="campos-sensor">
      <fieldset><legend>Identificación</legend>${campo('marca', 'Marca')}${campo('modelo', 'Modelo')}${campo('serie', 'Serie')}</fieldset>
      ${tr ? `<fieldset><legend>Transmisor (de la placa y la hoja técnica)</legend>
        ${campo('rango_min', 'Rango técnico mínimo (bar)', true, n)}${campo('rango_max', 'Rango técnico máximo (bar)', true, n)}
        ${campo('exactitud_pct', 'Exactitud (% del alcance)', false, n)}${campo('tolerancia_pct', 'Tolerancia de la prueba (%)', false, n + ' placeholder="vacía = la exactitud"')}
        <label class="ancho" style="flex-direction:row;align-items:center;gap:6px"><input type="checkbox" name="lazo_754" ${s?.lazo_754 === 0 || s?.lazo_754 === false ? '' : 'checked'}> El 754 alimenta el lazo (28 V). Desmárquelo si el transmisor tiene su propia fuente: el 754 solo mide los mA.</label></fieldset>`
      : `<fieldset><legend>Presostato</legend>
        ${campo('punto_disparo', 'Punto de disparo (bar)', true, n)}
        <label>Dispara${selCp('sube', [['true', 'subiendo'], ['false', 'bajando']], s?.sube === 0 ? 'false' : 'true')}</label>
        <label>Contacto${selCp('normal_cerrado', [['', '—'], ['true', 'Normalmente cerrado'], ['false', 'Normalmente abierto']], s?.normal_cerrado == null ? '' : String(s.normal_cerrado === 1))}</label>
        ${campo('tolerancia_disparo', 'Tolerancia del disparo (± bar)', false, n)}${campo('banda_min', 'Banda muerta mínima (bar)', false, n)}${campo('banda_max', 'Banda muerta máxima (bar)', false, n)}</fieldset>`}
      <fieldset><legend>Rango de operación (donde trabaja en el sistema; solo se registra, la prueba usa el rango técnico)</legend>
        ${campo('operacion_min', 'Operación mínima (bar)', false, n)}${campo('operacion_max', 'Operación máxima (bar)', false, n)}</fieldset>
      <label class="ancho" style="flex-direction:row;align-items:center;gap:6px"><input type="checkbox" name="ajustable" ${s?.ajustable === 1 ? 'checked' : ''}> Ajustable (la prueba es as-found y, si se ajusta, as-left)</label>
      <label class="ancho">Notas<textarea name="notas" maxlength="1000">${esc(v('notas'))}</textarea></label></div>`, {
    ok: s ? 'Guardar cambios' : 'Registrar', ancho: '760px',
    alAceptar: async (fd) => {
      const t = k => String(fd.get(k) ?? '').trim(), x = k => { const r = num(t(k)); if (Number.isNaN(r)) throw new Error('Hay un número mal escrito.'); return r; };
      const cuerpo = { ...(s || {}), tipo: s?.tipo || tipo, marca: t('marca'), modelo: t('modelo'), serie: t('serie'), ajustable: fd.get('ajustable') === 'on', notas: t('notas'), hart: s?.hart === 1, lazo_754: null };
      Object.assign(cuerpo, { operacion_min: x('operacion_min'), operacion_max: x('operacion_max') });
      if (tr) Object.assign(cuerpo, { rango_min: x('rango_min'), rango_max: x('rango_max'), exactitud_pct: x('exactitud_pct'), tolerancia_pct: x('tolerancia_pct'), lazo_754: fd.get('lazo_754') === 'on' });
      else Object.assign(cuerpo, { punto_disparo: x('punto_disparo'), sube: t('sube') === 'true', normal_cerrado: t('normal_cerrado') === '' ? null : t('normal_cerrado') === 'true',
        tolerancia_disparo: x('tolerancia_disparo'), banda_min: x('banda_min'), banda_max: x('banda_max') });
      const r = await cp(s ? 'sensores/' + s.id : 'sensores', { method: s ? 'PUT' : 'POST', json: cuerpo });
      toast(s ? 'Datos del sensor guardados en TRAZA.' : 'Sensor registrado en TRAZA.');
      await despues?.(r);
    }
  });
}

/* Corregir los datos del sensor instalado (rango de placa, tolerancia, disparo…): se leen completos de Gestor CP. */
async function editarSensorCp(cfg, despues) {
  const d = await cp('sensores/' + cfg.sensor.id);
  formSensorCp(d.sensor, cfg.tipo, despues);
}

/* Cambiar (o instalar) el sensor del tag: uno libre del mismo tipo o uno nuevo. El anterior queda en el historial del tag en Gestor CP. */
async function cambiarSensorCp(cfg, despues) {
  const tipo = cfg.tipo, s = cfg.sensor;
  const libres = await cp(`sensores?libres=true&tipo=${tipo}`).catch(() => []);
  dialogo(`${s ? 'Cambiar' : 'Instalar'} el sensor de ${cfg.tag}`, `<div class="sub">${s ? `Sensor actual: ${esc(sensorCpTxt(s))}${s.serie ? ' · S/N ' + esc(s.serie) : ''} (n.º ${s.id}). Use esto solo si el sensor físico es <b>otro</b>; para corregir el rango o la tolerancia use «Editar datos del sensor».` : 'Este tag todavía no tiene sensor en Gestor CP.'}</div>
    <label>Sensor</label><select name="sensor"><option value="">— Registrar un ${tipo} nuevo —</option>
      ${libres.map(x => `<option value="${x.id}">${esc(sensorCpTxt(x))}${x.serie ? ' · S/N ' + esc(x.serie) : ''} · ${tipo === 'transmisor' ? rangoTxt(x.rango_min, x.rango_max) : 'disparo ' + (x.punto_disparo ?? '—') + ' bar'} (n.º ${x.id}, libre)</option>`).join('')}</select>
    <label>Motivo</label><input type="text" name="motivo" maxlength="200" placeholder="${s ? 'Reemplazo por falla, cambio de modelo…' : 'Alta inicial'}">`, {
    ok: 'Continuar', alAceptar: async fd => {
      const sid = fd.get('sensor'), motivo = String(fd.get('motivo') || '').trim() || (s ? 'Cambio de sensor' : 'Registro inicial');
      const instalar = async id => { await cp('instalaciones', { json: { tid: cfg.tid, sensor_id: Number(id), motivo } }); toast('Sensor instalado en el tag.'); await despues?.(); };
      if (sid) { await instalar(sid); return; }
      setTimeout(() => formSensorCp(null, tipo, r => instalar(r.id)), 0);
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
