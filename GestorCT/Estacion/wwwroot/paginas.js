'use strict';
/* Gestor CT · Estación · páginas y menú.
   Inicio (ronda en curso de la central) → Preparar prueba (ficha obligatoria del sensor, preparar.js) → Prueba (1 Pozo, 2 Configurar e iniciar)
   · Tags (los de la ronda; otros, como entrada secundaria)
   · Mis pruebas · Sensores · Equipo (pozo, metrología, simulador en modo avanzado, historial y eventos).
   La prueba la ejecuta el motor: cambiar de página no la interrumpe (una franja avisa que hay una en curso). */

const EST_CAL = { al_dia: ['Al día', 'ok'], por_vencer: ['Por vencer', 'warn'], vencido: ['Vencido', 'err'], sin_prueba: ['Sin prueba', ''], no_aplica: ['No aplica', ''] };
const chipCal = e => { const [t, c] = EST_CAL[e] || [e, '']; return `<span class="pill ${c}">${t}</span>`; };
const chipRev = p => { const [t, c] = REV[p.estado] || [p.estado, '']; return `<span class="pill ${c}">${t}</span>`; };
const chipRes = r => { const [t, c] = RESULTADO[r] || [r || '—', '']; return `<span class="pill ${c}">${t}</span>`; };

/* ---------- Enrutador ---------- */
let paginaActual = '';
function irA(hash) { if (location.hash !== hash) location.hash = hash; else mostrarPagina(); }
function mostrarPagina() {
  const [ruta, qs] = location.hash.replace(/^#\/?/, '').split('?');
  const [nombre, ...resto] = ruta.split('/');
  const pag = ['inicio', 'prueba', 'preparar', 'tags', 'pruebas', 'sensores', 'equipo', 'calibracion'].includes(nombre) ? nombre : 'inicio';
  const params = Object.fromEntries(new URLSearchParams(qs || ''));
  paginaActual = pag;
  document.querySelectorAll('.pagina').forEach(p => p.hidden = p.dataset.pagina !== pag);
  // "Preparar prueba" no está en el menú: se marca Inicio, que es desde donde se llega.
  // Corregir una prueba (#/preparar/corregir/ID) se abre desde Mis pruebas.
  const marca = pag === 'preparar' ? (resto[0] === 'corregir' ? 'pruebas' : 'inicio') : pag === 'calibracion' ? 'equipo' : pag;
  document.querySelectorAll('#menu a').forEach(a => a.setAttribute('aria-current', a.getAttribute('href') === '#/' + marca ? 'page' : 'false'));
  document.body.dataset.pagina = pag;
  if (pag === 'prueba') { pintarFranjaTrabajo(); altoBarra(); redibujar(true); }
  if (pag === 'preparar') pintarPreparar(resto.map(decodeURIComponent));
  if (pag === 'inicio') pintarInicio();
  if (pag === 'tags') resto[0] ? pintarFichaTag(decodeURIComponent(resto[0])) : pintarTagsPagina(params);
  if (pag === 'sensores') resto[0] ? pintarFichaSensor(resto[0]) : pintarSensoresPagina(params);
  if (pag === 'pruebas') pintarRegistro(registro, true);
  if (pag === 'calibracion') pintarCalibracion();
  actualizarFranja(); window.scrollTo(0, 0);
}
window.addEventListener('hashchange', mostrarPagina);
document.addEventListener('ct-listo', () => { if (['inicio', 'tags', 'preparar', 'calibracion'].includes(paginaActual)) mostrarPagina(); });
document.addEventListener('ct-registro', () => { if (paginaActual === 'inicio') pintarResumenMisPruebas(); });

/* ---------- Franja "prueba en curso" y pasos guiados ---------- */
function actualizarFranja() {
  const on = !!estado?.barrido?.activo, cal = estado?.calibracion;
  const f = $('franjaPrueba');
  // Una calibración del pozo en curso también se avisa en las otras páginas (y si espera al operador, la franja lo pide).
  if (cal?.activo) {
    f.hidden = paginaActual === 'calibracion'; f.href = '#/calibracion'; f.classList.toggle('pide', !!cal.pregunta);
    f.querySelector('b').textContent = cal.pregunta ? 'Calibración del pozo: necesita al operador' : 'Calibración del pozo en curso';
    $('franjaTxt').textContent = cal.mensaje || ''; f.querySelector('.sub').textContent = 'Ver la calibración →';
    return;
  }
  f.href = '#/prueba'; f.classList.remove('pide'); f.querySelector('b').textContent = 'Prueba en curso'; f.querySelector('.sub').textContent = 'Ver la prueba →';
  f.hidden = !on || paginaActual === 'prueba';
  if (on) $('franjaTxt').textContent = `${estado.barrido.trabajo?.libre ? 'Prueba libre' : estado.barrido.trabajo?.tag || ''} · ${$('bannerTxt').textContent} · ${$('bannerT').textContent}`;
}
function actualizarPasos() {
  const s = estado; if (!s) return;
  // El tag ya viene preparado (ficha del sensor); sin él, el paso 2 lo recuerda. El paso 2 incluye el arranque ("Iniciar prueba").
  const on = !!s.barrido?.activo, p1 = !!s.conectado, tr = !!s.trabajo, listo = p1 && tr && !$('btnBarrido').disabled;
  // El paso vive en el encabezado de su tarjeta: se marca el encabezado y la tarjeta completa (borde del paso actual).
  const marcar = (id, ok, actual, txt) => {
    const p = $(id), sec = p.closest('.bsec');
    for (const el of [p, sec]) { el.classList.toggle('ok', ok); el.classList.toggle('actual', actual); }
    $(id + 'Txt').textContent = txt;
  };
  marcar('paso1', p1, !p1, p1 ? (s.simulado ? 'Simulador conectado' : `Conectado · ${s.ajustes?.puerto || ''}`) : 'Conecte el equipo');
  marcar('paso2', on, p1 && tr && !on, on ? 'Prueba en curso' : !tr ? 'Primero prepare el tag desde Inicio' : listo ? 'Lista · presione “Iniciar prueba”' : 'Puntos y registro');
}
setInterval(() => { actualizarFranja(); actualizarPasos(); }, 700);

/* ---------- Modo avanzado: el simulador solo aparece con el modo avanzado (Equipo) ---------- */
const avanzado = () => { try { return localStorage.getItem('ct.avanzado') === '1'; } catch { return false; } };
function aplicarAvanzado() {
  const av = avanzado(), simActivo = !!(estado?.conectado && estado?.simulado);
  $('eqAvanzado').checked = av;
  $('optSim').hidden = $('optSim').disabled = !av && !simActivo;   // si el simulador está conectado se deja ver para poder detenerlo
  if (!av && !simActivo && modoOrigen === 'sim') aplicarModo('equipo');
}
$('eqAvanzado').onchange = () => { try { localStorage.setItem('ct.avanzado', $('eqAvanzado').checked ? '1' : '0'); } catch { } aplicarAvanzado(); };
$('btnEqConfig').onclick = () => $('btnConfigFuente').click();
$('btnEqHistorial').onclick = () => abrirHistorial();
setInterval(() => { $('eqIdn').textContent = estado?.conectado ? `${estado.idn}${estado.simulado ? ' (simulador)' : ''}` : 'Sin conexión.'; }, 1500);

/* ---------- Ir a probar un tag (desde Inicio o Tags): primero "Preparar prueba" (ficha obligatoria del sensor) ---------- */
function probarTag(tid) {
  if (estado?.barrido?.activo) { aviso('warn', 'Hay una prueba en curso: termine o detenga esa prueba antes de preparar otro tag.'); irA('#/prueba'); return; }
  irA('#/preparar/' + enc(tid));
}

/* ---------- Datos de una ronda: tags de la central y cuáles ya se probaron en la ronda ----------
   Estado de cada tag en la ronda, según su prueba más reciente de la ronda:
     aprobada     → realizada y aprobada por el ingeniero
     por_aprobar  → realizada y enviada; el ingeniero todavía no la revisa (suele hacerlo días después)
     sin_enviar   → realizada y guardada en esta PC, todavía no enviada
     rechazada    → el ingeniero la rechazó: vuelve a pendientes para repetirla
   Las simuladas solo cuentan con el modo práctica del servidor (PermitirAprobarSimuladas); en producción no cuentan. */
const EST_RONDA = { aprobada: ['Aprobada', 'ok'], por_aprobar: ['Realizada · por aprobar', 'warn'], sin_enviar: ['Realizada · sin enviar', 'warn'], rechazada: ['Rechazada · repetir', 'err'] };
const chipRonda = e => { const [t, c] = EST_RONDA[e] || ['', '']; return t ? `<span class="pill ${c}">${t}</span>` : ''; };
async function datosRonda(r) {
  const [ts, ps] = await Promise.all([ct('tags?central=' + enc(r.central)), ct(`pruebas?central=${enc(r.central)}&simuladas=true&limite=2000`)]);
  const practica = !!YO?.aprobar_simuladas, ult = new Map();   // tid → { estado, inicio, prueba } de la prueba más reciente
  const anotar = (tid, estado, inicio, p = null) => { const t = new Date(inicio).getTime(), a = ult.get(tid); if (!a || t > a.t) ult.set(tid, { estado, t, p }); };
  // Correcciones (como en «Mis pruebas»): una prueba de esta PC que el servidor ya tiene con otro tag se corrigió de tag.
  // movidas: tag original → a qué tag pasó su prueba (para que el tag original no quede «pendiente» sin explicación).
  const local = new Map(registro.map(e => [e.id, e])), movidas = new Map();
  for (const p of ps) {
    if (p.ronda_id !== r.id || !p.tid || (p.simulada && !practica)) continue;
    anotar(p.tid, p.estado === 'aprobada' ? 'aprobada' : p.estado === 'rechazada' ? 'rechazada' : 'por_aprobar', p.inicio, p);
    const e = local.get(p.id);
    if (e?.tid && e.tid !== p.tid) movidas.set(e.tid, { a: p.tag_nombre || p.tid, inicio: p.inicio });
  }
  // Pruebas guardadas en esta PC que todavía no llegan al servidor (dentro de las fechas de la ronda).
  const desde = new Date(r.inicio + 'T00:00:00').getTime(), hasta = new Date(r.fin + 'T23:59:59').getTime();
  for (const e of registro) {
    const t = new Date(e.inicio).getTime();
    if (!e.tid || !['sin_enviar', 'pendiente', 'enviando'].includes(e.estado) || (e.simulada && !practica) || t < desde || t > hasta) continue;
    anotar(e.tid, 'sin_enviar', e.inicio, { inicio: e.inicio, tecnico_nombre: e.tecnicoNombre, resultado: e.resultado });   // datos para la lista (no es del servidor)
  }
  const tags = ts.filter(t => t.estado_cal !== 'no_aplica' && (r.tipo !== 'puntual' || (r.tags || []).includes(t.tid)));   // ronda puntual: solo sus tags
  tags.forEach(t => {
    const u = ult.get(t.tid), p = u?.p, e = p && local.get(p.id);
    t.estadoRonda = u?.estado || ''; t.hecho = ['aprobada', 'por_aprobar', 'sin_enviar'].includes(t.estadoRonda);
    // Lo mismo que muestra «Mis pruebas»: revisión, corrección por aprobar y, si se cambió el tag, cuál era antes.
    t.rev = p?.rev || 0; t.corrPendiente = (p?.correccion_pendiente || 0) > 0;
    t.antes = e?.tid && e.tid !== p.tid ? (e.tag || 'prueba libre') : null;
    t.movida = movidas.get(t.tid) || null;
    // Su prueba más reciente de la ronda: cuándo, quién y con qué resultado (para la lista de Inicio).
    t.prueba = p ? { inicio: p.inicio, tecnico: p.tecnico_nombre || p.tecnico || '', resultado: p.resultado } : null;
  });
  return { tags, hechos: tags.filter(t => t.hecho).length, aprobados: tags.filter(t => t.estadoRonda === 'aprobada').length, total: tags.length };
}
// Avance de la ronda: verde = aprobadas; claro = realizadas que esperan revisión o envío.
const barra = d => {
  const p = x => d.total ? 100 * x / d.total : 0, pr = Math.round(p(d.hechos));
  return `<div class="avance"><div class="avance-barra"><i style="width:${p(d.aprobados)}%"></i><i class="realizada" style="width:${p(d.hechos - d.aprobados)}%"></i></div>
    <span><b>${d.hechos}</b> de ${d.total} realizadas · ${pr} % · <b>${d.aprobados}</b> aprobada${d.aprobados === 1 ? '' : 's'}</span></div>`;
};

/* ---- Tags ordenados y separados por unidad generadora (28-11-2026): U1, U2…, luego los comunes de la central y al final los
   que no tienen unidad asignada. La unidad viene de la clasificación de TRAZA (campo unidad_gen de cada tag). ---- */
const ordenUnidad = u => !u ? 99 : u === 'COM' ? 90 : /^U\d+$/.test(u) ? +u.slice(1) : 50;
const textoUnidad = u => !u ? 'Sin unidad asignada' : u === 'COM' ? 'Comunes de la central' : /^U\d+$/.test(u) ? `Unidad ${u.slice(1)} · ${u}` : u;
/* Casa de máquinas: en una central con más de una (hoy CHAZ: CHAZ1 con su U1, CHAZ2 con U1 y U2), la U1 de cada casa es otro
   generador, así que se separan. Sale del nombre propuesto (CHAZ1_U1_…); si el tag no tiene, de su nombre (CHAZ_S2_… → CHAZ2).
   En las demás centrales la casa es la central y no se muestra. */
const casaPropuesta = t => { const c = String(t.central || ''), p = String(t.nombre_propuesto || '').split('_')[0]; return p !== c && p.startsWith(c) && /^\d+$/.test(p.slice(c.length)) ? p : null; };
function casasDe(ts) {
  const con = new Set(ts.filter(casaPropuesta).map(t => t.central));   // centrales con varias casas de máquinas
  return t => { if (!con.has(t.central)) return ''; const p = casaPropuesta(t); if (p) return p; const m = String(t.tag || '').match(/_S(\d+)_/); return m ? t.central + m[1] : t.central; };
}
// Orden: (central con «Todas») → casa de máquinas → unidad (U1, U2…, comunes, sin unidad) → tag.
function ordenarPorUnidad(ts, conCentral = false) {
  const casa = casasDe(ts);
  return [...ts].sort((a, b) => (conCentral ? String(a.central || '').localeCompare(String(b.central || '')) : 0)
    || casa(a).localeCompare(casa(b))
    || ordenUnidad(a.unidad_gen) - ordenUnidad(b.unidad_gen) || String(a.unidad_gen || '').localeCompare(String(b.unidad_gen || ''))
    || String(a.tag).localeCompare(String(b.tag)));
}
// Filas de una tabla con una fila-título antes de cada unidad («Unidad 1 · U1 · 12 tags»). ts ya ordenados con ordenarPorUnidad.
function filasPorUnidad(ts, cols, fila, conCentral = false) {
  const casa = casasDe(ts);
  const clave = t => (conCentral ? (t.central || '') + '|' : '') + casa(t) + '|' + (t.unidad_gen || '');
  const cuenta = new Map(); ts.forEach(t => cuenta.set(clave(t), (cuenta.get(clave(t)) || 0) + 1));
  let prev = null, html = '';
  for (const t of ts) {
    const k = clave(t);
    if (k !== prev) {
      const n = cuenta.get(k), cm = casa(t);
      const titulo = [conCentral && !cm ? t.central || '—' : '', cm, textoUnidad(t.unidad_gen)].filter(Boolean).join(' · ');
      html += `<tr class="fila-unidad"><td colspan="${cols}">${esc(titulo)} <span class="nota">· ${n} tag${n === 1 ? '' : 's'}</span></td></tr>`;
      prev = k;
    }
    html += fila(t);
  }
  return html;
}

/* Pestañas por unidad (28-11-2026): se ve una unidad a la vez. Grupos en orden (U1, U2…, comunes, sin unidad; en CHAZ por casa
   de máquinas). La pestaña elegida se recuerda por central en el navegador. */
function gruposUnidad(ts) {
  const casa = casasDe(ts), m = new Map();
  for (const t of ordenarPorUnidad(ts)) {
    const k = casa(t) + '|' + (t.unidad_gen || '');
    if (!m.has(k)) m.set(k, { k, titulo: [casa(t), t.unidad_gen === 'COM' ? 'Comunes' : t.unidad_gen || 'Sin unidad'].filter(Boolean).join(' · '), tags: [] });
    m.get(k).tags.push(t);
  }
  return [...m.values()];
}
const leerPestana = c => { try { return localStorage.getItem('ct.unidad.' + c); } catch { return null; } };
const guardarPestana = (c, k) => { try { localStorage.setItem('ct.unidad.' + c, k); } catch { } };
// Barra de pestañas: «U1 · 3/23» (realizadas/total si se da hecho()).
const barraPestanas = (grupos, sel, hecho) => grupos.length < 2 ? '' : `<div class="pestanas-unidad" role="tablist">${grupos.map(g => `<button type="button" role="tab" aria-selected="${g.k === sel}" class="pestana-unidad${g.k === sel ? ' activa' : ''}" data-unidad="${esc(g.k)}">${esc(g.titulo)} <span>${hecho ? `${g.tags.filter(hecho).length}/` : ''}${g.tags.length}</span></button>`).join('')}</div>`;

/* ================= Inicio ================= */
async function pintarInicio() {
  const v = $('pgInicio');
  if (!YO || ctError) { v.innerHTML = `<div class="pg-cab"><h2>Inicio</h2></div>${ctError ? `<div class="tarjeta"><p class="no">${esc(ctError)}</p></div>` : '<p class="nota">Conectando con el servidor del Gestor CT…</p>'}`; return; }
  const rondas = misRondas.en_curso;
  let central = (() => { try { return localStorage.getItem('ct.inicio.central'); } catch { return null; } })();
  if (!rondas.some(r => r.central === central)) central = rondas[0]?.central;
  const r = rondas.find(x => x.central === central);
  v.innerHTML = `<div class="pg-cab"><h2>Hola, ${esc(YO.nombre.split(' ')[0])}</h2>
      ${rondas.length > 1 ? `<label class="filtro-inline">Central<select id="inCentral">${rondas.map(x => `<option ${x.central === central ? 'selected' : ''}>${esc(x.central)}</option>`).join('')}</select></label>` : ''}</div>
    <div id="inResumen"></div>
    ${r ? `<div class="tarjeta" id="inRonda"><p class="nota">Cargando la ronda…</p></div>`
      : `<div class="tarjeta"><div class="tarjeta-cab"><h2>Sin ronda en curso</h2></div>
         <p>No tiene una ronda en curso asignada hoy.</p>
         ${misRondas.proximas.length ? `<p class="nota">Próximas rondas: ${misRondas.proximas.map(p => `<b>${esc(p.nombre)}</b> (${fechaCorta(p.inicio)} – ${fechaCorta(p.fin)})`).join(' · ')}</p>` : ''}
         <div class="botones"><a class="boton" href="#/preparar/libre">Prueba libre (sensor sin tag)…</a><a class="enlace" href="#/tags?central=">Buscar otro tag (fuera de ronda)…</a></div></div>`}
    ${trabajoPreparadoHtml()}`;
  pintarResumenMisPruebas();
  const sc = $('inCentral'); if (sc) sc.onchange = () => { try { localStorage.setItem('ct.inicio.central', sc.value); } catch { } pintarInicio(); };
  if (!r) return;
  const d = await datosRonda(r).catch(e => ({ error: e.message }));
  if (d.error) { $('inRonda').innerHTML = `<p class="no">${esc(d.error)}</p>`; return; }
  // Pestañas por unidad: pendientes, realizados y «siguiente tag» son los de la unidad elegida. La barra de avance es de toda la ronda.
  const grupos = gruposUnidad(d.tags);
  // Buscador: busca dentro de la unidad elegida (pestaña). Palabras separadas deben aparecer todas, en cualquier orden y por partes:
  // «CEG Metal» encuentra CHOCO2_U1_CEG_RH_TEMP_METAL. Mira tag, descripción, TG-, serie del sensor y nombre propuesto.
  let filtro = '';
  // Las palabras se separan solo por espacios; una palabra con «_» o «-» («w_3») se busca tal cual o con espacios en su lugar.
  const plano = s => String(s || '').toLowerCase().normalize('NFD').replace(/[̀-ͯ]/g, '');
  const espaciado = s => s.replace(/[_\-.·]+/g, ' ');
  const coincide = (t, palabras) => { const x = plano(`${t.tag} ${t.descripcion} ${t.tid} ${t.sensor_serie} ${t.nombre_propuesto}`), xe = espaciado(x); return palabras.every(p => x.includes(p) || xe.includes(espaciado(p))); };
  const listas = (ts, titulo) => {
    const palabras = plano(filtro).split(/\s+/).filter(Boolean), ver = palabras.length ? ts.filter(t => coincide(t, palabras)) : ts;
    const pend = ver.filter(t => !t.hecho), hechos = ver.filter(t => t.hecho);
    return `${palabras.length ? `<p class="nota">${ver.length} coincidencia${ver.length === 1 ? '' : 's'}${titulo ? ' en ' + esc(titulo) : ''}${ver.length ? '' : ' · pruebe con otra parte del nombre, la descripción o la serie'}</p>` : ''}
      <div class="dos-col">
        <div><h3>Pendientes (${pend.length})</h3>${tablaTagsCorta(pend, true)}</div>
        <div><h3>Realizados en la ronda (${hechos.length})</h3>${tablaTagsCorta(hechos, false)}</div>
      </div>`;
  };
  const enlazarListas = () => {
    v.querySelectorAll('#inListas [data-probar]').forEach(b => b.onclick = ev => { ev.stopPropagation(); probarTag(b.dataset.probar); });
    v.querySelectorAll('#inListas tr[data-ficha]').forEach(tr => tr.onclick = () => irA('#/tags/' + enc(tr.dataset.ficha)));
  };
  const pintar = () => {
    let sel = leerPestana(r.central); if (!grupos.some(g => g.k === sel)) sel = grupos[0]?.k;
    const g = grupos.find(x => x.k === sel), ts = g ? g.tags : d.tags;
    const pend = ts.filter(t => !t.hecho), sig = pend[0];
    $('inRonda').innerHTML = `<div class="tarjeta-cab"><h2>Ronda ${esc(r.nombre)}</h2>${r.tipo === 'puntual' ? `<span class="pill info">Puntual · ${(r.tags || []).length} tags</span>` : ''}<span class="pill ok">En curso</span></div>
      <p class="nota">${esc(r.central)} · ${fechaCorta(r.inicio)} – ${fechaCorta(r.fin)}${r.notas ? ' · ' + esc(r.notas) : ''}</p>
      ${barra(d)}
      ${barraPestanas(grupos, sel, t => t.hecho)}
      ${sig ? `<div class="botones"><button class="primario" id="inSiguiente">Preparar el siguiente tag: ${esc(sig.tag)}</button></div>` : `<p class="ok-txt"><b>✔ Todos los tags${grupos.length > 1 && g ? ' de ' + esc(g.titulo) : ' de la ronda'} tienen su prueba realizada.</b></p>`}
      <label class="buscador-ronda"><span aria-hidden="true">🔍</span><input id="inBuscar" type="search" value="${esc(filtro)}" placeholder="Buscar en ${grupos.length > 1 && g ? esc(g.titulo) : "la ronda"}: tag, descripción, TG- o serie (varias palabras)…" autocomplete="off"></label>
      <div id="inListas">${listas(ts, grupos.length > 1 ? g?.titulo : null)}</div>`;
    const bs = $('inSiguiente'); if (bs) bs.onclick = () => probarTag(sig.tid);
    v.querySelectorAll('[data-unidad]').forEach(b => b.onclick = () => { guardarPestana(r.central, b.dataset.unidad); pintar(); });
    // Al escribir solo se rehacen las listas (el cuadro de búsqueda no pierde el foco). Esc borra la búsqueda.
    const bi = $('inBuscar');
    bi.oninput = () => { filtro = bi.value; $('inListas').innerHTML = listas(ts, grupos.length > 1 ? g?.titulo : null); enlazarListas(); };
    bi.onkeydown = ev => { if (ev.key === 'Escape' && bi.value) { ev.preventDefault(); ev.stopPropagation(); bi.value = ''; bi.oninput(); } };
    enlazarListas();
  };
  pintar();
}
function tablaTagsCorta(ts, conBoton, unidadDe = null) {
  if (!ts.length) return '<p class="nota">—</p>';
  // Pendientes: botón Preparar (y aviso si fue rechazada). Realizados: el estado (aprobada, por aprobar o sin enviar).
  // Vienen de una sola unidad (la pestaña elegida); al buscar, de todas, y cada fila muestra su unidad (unidadDe: tid → título).
  // Correcciones (igual que «Mis pruebas»): «corregida · antes: …», Rev. N y «Corrección por aprobar»; y, en el tag original,
  // a qué tag se pasó su prueba.
  // Texto corto debajo del estado (sin más pastillas, para que la columna quede ordenada): «Rev. 1 · corrección por aprobar».
  const corr = t => t.rev > 0 || t.corrPendiente ? `<div class="corr-ronda">${[t.rev > 0 && `Rev. ${t.rev}`, t.corrPendiente && '<span class="corr-pend">corrección por aprobar</span>'].filter(Boolean).join(' · ')}</div>` : '';
  const notaCorr = t => `${t.antes ? `<div class="nota">corregida · antes: ${esc(t.antes)}</div>` : ''}${t.movida && !t.hecho ? `<div class="nota">su prueba del ${fechaCorta(t.movida.inicio)} se corrigió a ${esc(t.movida.a)}</div>` : ''}`;
  // Sin columna de serie (más espacio para el nombre): la serie va bajo la descripción solo si es real (no «NA»).
  // «sin sensor» solo si el tag no tiene sensor instalado (sensor_id); la serie es opcional desde el 30-11-2026.
  const serie = t => !t.sensor_id ? '<div class="nota no">sin sensor</div>' : serieValida(t.sensor_serie) ? `<div class="nota">S/N <span class="mono">${esc(t.sensor_serie)}</span></div>` : '';
  // Prueba más reciente de la ronda: fecha y hora, técnico y resultado («28/11/2026 11:52 · Álvaro Sossa · No cumple»).
  const fh = iso => new Date(iso).toLocaleString('es-CR', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: false });
  const prueba = t => { const p = t.prueba; if (!p?.inicio) return ''; const [rt, rc] = RESULTADO[p.resultado] || ['', ''];
    return `<div class="prueba-ronda">🕒 ${esc(fh(p.inicio))}${p.tecnico ? ` · ${esc(p.tecnico)}` : ''}${rt ? ` · <span class="res-${rc || 'n'}">${rt}</span>` : ''}</div>`; };
  return `<div class="tabla-scroll"><table class="tabla compacta lista-tags"><tbody>${ts.map(t => `<tr class="clic" data-ficha="${esc(t.tid)}"><td><b class="mono">${esc(t.tag)}</b>${unidadDe ? ` <span class="pill info">${esc(unidadDe.get(t.tid) || '')}</span>` : ''}<div class="nota">${esc(t.descripcion || '')}</div>${prueba(t)}${serie(t)}${notaCorr(t)}</td>
    <td class="acc-ronda">${conBoton ? `${chipRonda(t.estadoRonda)}${corr(t)} <button data-probar="${esc(t.tid)}">Preparar</button>` : chipRonda(t.estadoRonda) + corr(t)}</td></tr>`).join('')}</tbody></table></div>`;
}
function pintarResumenMisPruebas() {
  const box = $('inResumen'); if (!box) return;
  const sin = registro.filter(e => e.estado === 'sin_enviar').length, pend = registro.filter(e => ['pendiente', 'enviando', 'rechazada'].includes(e.estado)).length;
  const rep = typeof porRepetir === 'function' ? porRepetir().length : 0;
  const items = [sin && `<a href="#/pruebas" data-fil="sin_enviar" class="aviso-in warn"><b>${sin}</b> prueba${sin > 1 ? 's' : ''} sin enviar · revisar y enviar</a>`,
    pend && `<a href="#/pruebas" data-fil="pendiente" class="aviso-in warn"><b>${pend}</b> sin llegar al servidor</a>`,
    rep && `<a href="#/pruebas" data-fil="rechazada_ing" class="aviso-in err"><b>${rep}</b> rechazada${rep > 1 ? 's' : ''} por el ingeniero · repetir</a>`].filter(Boolean);
  box.innerHTML = items.length ? `<div class="avisos-in">${items.join('')}</div>` : '';
  box.querySelectorAll('[data-fil]').forEach(a => a.onclick = () => { $('regFiltro').value = a.dataset.fil; });
}

/* ================= Tags ================= */
/* Tags: la misma página que en el Gestor CT (filtros Central · Estado · Buscar y la misma tabla). Es de consulta: cualquier tag de
   cualquier central. Por defecto filtra la central de su ronda en curso y, si la central tiene ronda, agrega la columna "Ronda".
   Para probar se abre la ficha del tag ("Preparar prueba"); fuera de su ronda, la ficha pide el motivo (opción C). */
// Próxima prueba de un tag (mismo criterio que el Gestor CT): la próxima ronda abierta de su central en la que todavía no se probó.
const diaLocal = iso => { const d = new Date(iso); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };
function textoProxima(t, rondas) {
  if (t.estado_cal === 'no_aplica') return '';
  const hoy = diaLocal(new Date().toISOString()), ult = t.ultima_prueba ? diaLocal(t.ultima_prueba) : null;
  const r = rondas.filter(x => x.central === t.central && (x.tipo !== 'puntual' || (x.tags || []).includes(t.tid)) && x.estado !== 'cerrada' && x.fin >= hoy && !(ult && ult >= x.inicio && ult <= x.fin))
    .sort((a, b) => a.inicio.localeCompare(b.inicio))[0];
  return `<div class="nota">${r ? `Próxima prueba: <b>${fechaCorta(r.inicio)}</b>` : t.vence ? `Probar antes del ${fechaCorta(t.vence)}` : 'Sin ronda programada'}</div>`;
}
async function pintarTagsPagina(prm) {
  const v = $('pgTags');
  if (!YO || ctError) { v.innerHTML = `<div class="pg-cab"><h2>Tags</h2></div><p class="${ctError ? 'no' : 'nota'}">${esc(ctError || 'Conectando…')}</p>`; return; }
  // Sin central en la dirección: la de la ronda en curso (la misma que eligió en Inicio). "Todas" = central vacía.
  let pref = null; try { pref = localStorage.getItem('ct.inicio.central'); } catch { }
  const central = 'central' in prm ? prm.central : (centralesRonda().includes(pref) ? pref : centralesRonda()[0] || '');
  const estado = prm.estado || '', q = prm.q || '';
  v.innerHTML = '<div class="pg-cab"><h2>Tags de temperatura</h2></div><p class="nota">Cargando…</p>';
  let centrales, lista, rondas;
  try {
    [centrales, lista, rondas] = await Promise.all([ct('centrales'), ct('tags?' + new URLSearchParams({ central, q, estado })), ct('rondas').catch(() => [])]);
  } catch (e) { v.innerHTML = `<div class="pg-cab"><h2>Tags de temperatura</h2></div><p class="no">${esc(e.message)}</p>`; return; }
  // Central con ronda en curso del técnico: estado de cada tag en la ronda (aprobada, por aprobar, sin enviar, rechazada).
  const r = central ? misRondas.en_curso.find(x => x.central === central) : null;
  const d = r ? await datosRonda(r).catch(() => null) : null;
  const estR = new Map((d?.tags || []).map(t => [t.tid, t.estadoRonda]));
  // Con una central: pestañas por unidad (una a la vez). Con «Todas»: todas, separadas por central y unidad.
  const ncols = 6 + (central ? 0 : 1) + (d ? 1 : 0);
  const grupos = central ? gruposUnidad(lista) : [];
  let sel = leerPestana(central); if (!grupos.some(g => g.k === sel)) sel = grupos[0]?.k;
  const vis = grupos.find(g => g.k === sel)?.tags || lista;
  const fila = t => `<tr class="clic" data-ficha="${esc(t.tid)}">
      <td class="mono">${esc(t.tid)}</td><td><b class="mono">${esc(t.tag)}</b><div class="nota">${esc(t.descripcion || '')}</div></td>
      ${central ? '' : `<td>${esc(t.central)}</td>`}
      <td>${t.sensor_id ? `${esc(t.sensor_modelo || '')}<div class="nota mono">${esc(t.sensor_serie)}</div>` : '<span class="no">Sin sensor registrado</span>'}</td>
      <td>${fechaCorta(t.ultima_aprobada)}</td>
      <td>${t.vence ? `${fechaCorta(t.vence)}<div class="nota">${t.dias_para_vencer < 0 ? `hace ${-t.dias_para_vencer} días` : `en ${t.dias_para_vencer} días`}</div>` : '—'}</td>
      <td>${chipCal(t.estado_cal)}${t.pendientes ? ` <span class="pill warn">${t.pendientes} por aprobar</span>` : ''}${textoProxima(t, rondas)}</td>
      ${d ? `<td>${t.estado_cal === 'no_aplica' || !estR.has(t.tid) ? '' : chipRonda(estR.get(t.tid)) || '<span class="pill">Pendiente</span>'}</td>` : ''}</tr>`;
  const filas = central ? vis.map(fila).join('') : filasPorUnidad(ordenarPorUnidad(lista, true), ncols, fila, true);
  v.innerHTML = `<div class="pg-cab"><h2>Tags de temperatura${central ? ' · ' + esc(central) : ''}</h2></div>
    ${d ? `<div class="tarjeta"><div class="tarjeta-cab"><h2>Ronda ${esc(r.nombre)}</h2>${r.tipo === 'puntual' ? `<span class="pill info">Puntual · ${(r.tags || []).length} tags</span>` : ''}<span class="pill ok">En curso</span></div>${barra(d)}</div>` : ''}
    <form class="tarjeta filtros-tags" id="tgFiltros">
      <label>Central<select name="central"><option value="">Todas</option>${centrales.map(c => `<option ${c.central === central ? 'selected' : ''}>${esc(c.central)}</option>`).join('')}</select></label>
      <label>Estado<select name="estado"><option value="">Todos</option>${Object.entries(EST_CAL).map(([k, [t]]) => `<option value="${k}" ${k === estado ? 'selected' : ''}>${t}</option>`).join('')}</select></label>
      <label class="crece">Buscar<input name="q" type="search" value="${esc(q)}" placeholder="Tag, descripción, ID o serie del sensor"></label>
      <button class="primario">Filtrar</button><span class="nota">${lista.length} tags</span>
    </form>
    <div class="tarjeta">${barraPestanas(grupos, sel)}<div class="tabla-scroll sin-limite"><table class="tabla compacta lista-tags">
      <thead><tr><th>ID</th><th>Tag</th>${central ? '' : '<th>Central</th>'}<th>Sensor instalado</th><th>Última aprobada</th><th>Vence</th><th>Estado</th>${d ? '<th>Ronda</th>' : ''}</tr></thead>
      <tbody>${filas || '<tr><td colspan="8" class="nota">Sin resultados.</td></tr>'}</tbody></table></div></div>`;
  v.querySelectorAll('[data-unidad]').forEach(b => b.onclick = () => { guardarPestana(central, b.dataset.unidad); pintarTagsPagina(prm); });
  const fm = $('tgFiltros');
  // La central va siempre en la dirección (también vacía = Todas), así el filtro elegido se respeta al volver.
  fm.onsubmit = ev => { ev.preventDefault(); const fd = new FormData(fm); irA('#/tags?' + new URLSearchParams([['central', fd.get('central') || ''], ...[...fd].filter(([k, x]) => k !== 'central' && x)])); };
  fm.central.onchange = fm.estado.onchange = () => fm.requestSubmit();
  v.querySelectorAll('tr[data-ficha]').forEach(tr => tr.onclick = () => irA('#/tags/' + enc(tr.dataset.ficha)));
}
async function pintarFichaTag(tid) {
  const v = $('pgTags');
  v.innerHTML = '<p class="nota">Cargando…</p>';
  let d; try { d = await ct('tags/' + enc(tid)); } catch (e) { v.innerHTML = `<p class="no">${esc(e.message)}</p>`; return; }
  const t = d.tag, actual = d.instalaciones.find(i => !i.hasta), enRonda = centralesRonda().includes(t.central);
  v.innerHTML = `<div class="migas"><a href="javascript:history.back()">← Volver</a></div>
    <div class="pg-cab"><h2 class="mono">${esc(t.tag)}</h2>${chipCal(t.estado_cal)}
      <button id="ftEtiqueta" title="Etiqueta para este tag (sin hacer una prueba)">🏷 Imprimir etiqueta</button>
      <button class="primario" id="ftProbar">${enRonda ? 'Preparar prueba' : 'Preparar prueba (fuera de ronda)…'}</button></div>
    <div class="dos-col">
      <div class="tarjeta"><h3>Tag</h3><dl class="kv">
        <dt>ID</dt><dd class="mono">${esc(t.tid)}</dd><dt>Central</dt><dd>${esc(t.central)}${enRonda ? '' : ' <span class="pill warn">fuera de su ronda</span>'}</dd>
        <dt>Descripción</dt><dd>${esc(t.descripcion || '—')}</dd><dt>Rango Historian</dt><dd>${t.min_eu ?? '—'} a ${t.max_eu ?? '—'} ${esc(t.unidad || '')}</dd>
        <dt>Última aprobada</dt><dd>${fechaCorta(t.ultima_aprobada)}</dd><dt>Vence</dt><dd>${fechaCorta(t.vence)}</dd></dl></div>
      <div class="tarjeta"><h3>Sensor instalado</h3>${actual ? `<dl class="kv"><dt>Sensor</dt><dd><a href="#/sensores/${actual.sensor_id}">${esc(nombreSensor(actual))}</a></dd>
          <dt>Serie</dt><dd class="mono">${serieTxt(actual)}</dd><dt>Tipo</dt><dd>${esc(actual.elemento || actual.tipo)}${actual.clase ? ' · clase ' + esc(actual.clase) : ''}</dd>
          <dt>Desde</dt><dd>${fechaCorta(actual.desde)}</dd></dl>` : '<p class="no">Sin sensor registrado.</p>'}</div>
    </div>
    ${d.pruebas.length ? `<div class="tarjeta"><div class="cabecera-tarjeta"><h3>Última prueba</h3><button data-infserv="${d.pruebas[0].id}">Informe</button></div>
      <div id="ftUltima"><p class="nota">Cargando gráficas…</p></div></div>` : ''}
    <div class="tarjeta"><h3>Historial de pruebas</h3>${tablaPruebasServ(d.pruebas)}</div>
    <div class="tarjeta"><h3>Sensores que tuvo este tag</h3>${d.instalaciones.length ? `<div class="tabla-scroll"><table class="tabla compacta"><thead><tr><th>Desde</th><th>Hasta</th><th>Sensor</th><th>Serie</th><th>Motivo</th></tr></thead><tbody>
      ${d.instalaciones.map(i => `<tr class="clic" data-sensor="${i.sensor_id}"><td>${fechaCorta(i.desde)}</td><td>${i.hasta ? fechaCorta(i.hasta) : '<span class="pill ok">Instalado</span>'}</td>
        <td>${esc(nombreSensor(i))}</td><td class="mono">${serieTxt(i)}</td><td>${esc(i.motivo || '')}${i.motivo_retiro ? `<div class="nota">Retiro: ${esc(i.motivo_retiro)}</div>` : ''}</td></tr>`).join('')}
      </tbody></table></div>` : '<p class="nota">Sin registros.</p>'}</div>`;
  $('ftProbar').onclick = () => probarTag(t.tid);
  $('ftEtiqueta').onclick = () => etiquetaDeTag($('ftEtiqueta'), t, actual);
  enlazarPruebasServ(v);
  // Gráficas de la última prueba del tag (la más reciente), con el mismo dibujo del informe.
  if (d.pruebas.length) ct('pruebas/' + d.pruebas[0].id + '?muestras=true')
    .then(u => { const c = $('ftUltima'); if (c) { const { pq, ex } = paqueteDeServidor(u); c.innerHTML = GestorCTInforme.compacto(pq, ex); } })
    .catch(e => { const c = $('ftUltima'); if (c) c.innerHTML = `<p class="no">No se pudo cargar la prueba: ${esc(e.message)}</p>`; });
  v.querySelectorAll('tr[data-sensor]').forEach(tr => tr.onclick = () => irA('#/sensores/' + tr.dataset.sensor));
}
function tablaPruebasServ(ps) {
  if (!ps?.length) return '<p class="nota">Sin pruebas registradas.</p>';
  return `<div class="tabla-scroll"><table class="tabla compacta"><thead><tr><th>Fecha</th><th>Tipo</th><th>Sensor</th><th>Técnico</th><th>Resultado</th><th>Revisión</th><th></th></tr></thead><tbody>
    ${ps.map(p => `<tr><td>${new Date(p.inicio).toLocaleString()}</td><td>${TIPO_PRUEBA[p.tipo] || p.tipo}${p.momento ? ' · ' + MOMENTO[p.momento] : ''}${p.fuera_ronda ? ' <span class="pill warn" title="' + esc(p.motivo_fuera_ronda || '') + '">fuera de ronda</span>' : ''}</td>
      <td class="mono">${esc(p.sensor_serie || '')}</td><td>${esc(p.tecnico_nombre || p.tecnico)}</td><td>${chipRes(p.resultado)}</td>
      <td>${chipRev(p)}${p.observaciones ? `<div class="nota">${esc(p.observaciones)}</div>` : ''}</td><td><button data-infserv="${p.id}">Informe</button></td></tr>`).join('')}</tbody></table></div>`;
}
function enlazarPruebasServ(v) { v.querySelectorAll('[data-infserv]').forEach(b => b.onclick = () => abrirInformeServidor(b.dataset.infserv)); }

/* Informe de una prueba guardada en el servidor (cualquier prueba del historial), con el mismo formato común. */
const jsonSeguro = s => { try { return s ? JSON.parse(s) : null; } catch { return null; } };
let infServ = null;
function paqueteDeServidor(d) {
  const p = d.prueba;
  const pq = { id: p.id, tipo: p.tipo, momento: p.momento, inicio: p.inicio, fin: p.fin, terminacion: p.terminacion, simulada: !!p.simulada, estacion: p.estacion,
    version_estacion: p.version_estacion, equipo: jsonSeguro(p.equipo_json) || {}, config: jsonSeguro(p.config_json) || {}, sensor: jsonSeguro(p.sensor_json) || d.sensor || {},
    clase_objetivo: p.clase_objetivo, resultado: p.resultado, notas: p.notas, fuera_ronda: !!p.fuera_ronda, motivo_fuera_ronda: p.motivo_fuera_ronda,
    ficha: jsonSeguro(p.ficha_json), puntos: d.puntos, muestras: d.muestras || [] };
  const ex = { tag: p.tag_nombre, tid: p.tid, central: p.central, descripcion: p.tag_descripcion, tecnico: p.tecnico_nombre || p.tecnico, ronda: p.ronda_nombre,
    estado: p.estado, revisor: p.revisor_nombre || p.revisor, revisada: p.revisada, observaciones_ingeniero: p.observaciones, hash: p.hash,
    urlFoto: n => `api/ct/pruebas/${p.id}/fotos/${n}` };
  return { pq, ex };
}
async function abrirInformeServidor(id) {
  let d; try { d = await ct('pruebas/' + id + '?muestras=true'); } catch (e) { aviso('error', e.message); return; }
  const p = d.prueba, { pq, ex } = paqueteDeServidor(d);
  infServ = { pq, ex };
  $('isTitulo').textContent = `Informe · ${p.tag_nombre || 'Prueba libre'}`;
  $('isCuerpo').innerHTML = GestorCTInforme.html(pq, ex);
  $('dlgInfServ').showModal(); $('dlgInfServ').scrollTop = 0;
}
$('btnIsPdf').onclick = () => infServ && GestorCTInforme.imprimir(infServ.pq, infServ.ex);
$('btnIsCerrar').onclick = () => $('dlgInfServ').close();

/* ================= Sensores ================= */
async function pintarSensoresPagina(prm) {
  const v = $('pgSensores');
  v.innerHTML = `<div class="pg-cab"><h2>Sensores</h2><label class="filtro-inline">Buscar<input id="snQ" type="search" placeholder="Serie, fabricante, modelo o tag" value="${esc(prm.q || '')}"></label>
    <button class="primario" id="snNuevo">Nuevo sensor</button></div><div class="tarjeta" id="snLista"><p class="nota">Cargando…</p></div>`;
  $('snNuevo').onclick = () => formSensor(null, s => irA('#/sensores/' + s.id));
  let lista = [];
  try { lista = await ct('sensores'); } catch (e) { $('snLista').innerHTML = `<p class="no">${esc(e.message)}</p>`; return; }
  const pintar = () => {
    const q = $('snQ').value.trim().toLowerCase();
    const fil = lista.filter(s => !q || `${s.serie} ${s.fabricante} ${s.modelo} ${s.elemento} ${s.tag} ${s.central}`.toLowerCase().includes(q));
    // Agrupado por tipo: fabricante + modelo + elemento + hilos + clase; cada tipo se despliega.
    const grupos = [...fil.reduce((m, s) => { const k = [s.fabricante, s.modelo, s.elemento || s.tipo, s.hilos, s.clase].join('|'); (m.get(k) || m.set(k, []).get(k)).push(s); return m; }, new Map()).values()]
      .sort((a, b) => b.length - a.length);
    $('snLista').innerHTML = `<p class="nota">${grupos.length} tipos · ${fil.length} sensores</p><div class="tabla-scroll sin-limite"><table class="tabla compacta"><thead><tr><th>Tipo de sensor</th><th>Elemento</th><th>Clase</th><th>Cantidad</th><th>Instalados</th><th>Libres</th></tr></thead><tbody>
      ${grupos.map((g, i) => { const s0 = g[0], inst = g.filter(s => s.tid).length;
        return `<tr class="clic grupo" data-grupo="${i}"><td><span class="flecha-grupo">▸</span> <b>${esc(nombreSensor(s0))}</b></td><td>${esc(s0.elemento || s0.tipo)}${s0.hilos ? ` · ${s0.hilos} hilos` : ''}</td>
          <td>${esc(s0.clase || '—')}</td><td><b>${g.length}</b></td><td>${inst}</td><td>${g.length - inst || ''}</td></tr>
          <tr class="detalle-grupo" data-detalle="${i}" hidden><td colspan="6"><table class="tabla compacta"><tbody>${g.map(s => `<tr class="clic" data-sensor="${s.id}"><td class="mono">${serieTxt(s)} <span class="nota">n.º ${s.id}</span></td>
            <td>${s.tid ? `<span class="mono">${esc(s.tag)}</span> · ${esc(s.central)}` : '<span class="pill">Libre</span>'}</td></tr>`).join('')}</tbody></table></td></tr>`; }).join('') || '<tr><td colspan="6" class="nota">Sin sensores.</td></tr>'}
      </tbody></table></div>`;
    $('snLista').querySelectorAll('tr.grupo').forEach(tr => tr.onclick = () => { const d = $('snLista').querySelector(`[data-detalle="${tr.dataset.grupo}"]`); d.hidden = !d.hidden; tr.querySelector('.flecha-grupo').textContent = d.hidden ? '▸' : '▾'; });
    $('snLista').querySelectorAll('tr[data-sensor]').forEach(tr => tr.onclick = () => irA('#/sensores/' + tr.dataset.sensor));
  };
  $('snQ').oninput = pintar; pintar();
}
async function pintarFichaSensor(id) {
  const v = $('pgSensores');
  v.innerHTML = '<p class="nota">Cargando…</p>';
  let d; try { d = await ct('sensores/' + id); } catch (e) { v.innerHTML = `<p class="no">${esc(e.message)}</p>`; return; }
  const s = d.sensor, dd = (k, t, u = '') => s[k] != null && s[k] !== '' ? `<dt>${t}</dt><dd>${esc(s[k])}${u}</dd>` : '';
  v.innerHTML = `<div class="migas"><a href="javascript:history.back()">← Volver</a></div>
    <div class="pg-cab"><h2>${esc(nombreSensor(s))} · <span class="mono">${serieTxt(s)}</span> <span class="nota">n.º ${s.id}</span></h2><button id="fsEditar">Editar datos</button>
      <button id="fsEtiqueta" title="Etiqueta para este sensor (sin hacer una prueba)">🏷 Imprimir etiqueta</button>
      ${d.instalaciones.some(i => !i.hasta) ? '' : `<a class="boton primario" href="#/preparar/libre/${s.id}">Prueba libre con este sensor</a>`}</div>
    <div class="dos-col">
      <div class="tarjeta"><h3>Datos del sensor</h3><dl class="kv"><dt>Tipo</dt><dd>${esc(TIPO_SENSOR[s.tipo] || s.tipo)}</dd>${dd('elemento', 'Elemento')}${dd('r0', 'R0', ' Ω')}${dd('hilos', 'Hilos')}
        ${dd('clase', 'Clase IEC 60751')}${dd('r_cable_ohm', 'R de cable', ' Ω')}${dd('cable_m', 'Largo del cable', ' m')}${s.diametro_vaina_mm ? `<dt>Diámetro de vaina</dt><dd>${esc(/^na$/i.test(s.diametro_vaina_mm) ? 'NA' : s.diametro_vaina_mm + ' mm')}</dd>` : ''}
        ${s.longitud_pulg ? `<dt>Longitud total</dt><dd>${esc(conPulg(s.longitud_pulg))}</dd>` : ''}${s.insercion_pulg ? `<dt>Inserción en la funda</dt><dd>${esc(conPulg(s.insercion_pulg))}</dd>` : ''}${dd('material_vaina', 'Material vaina/funda')}${dd('cabezal', 'Cabezal')}${dd('notas', 'Notas')}</dl></div>
      <div class="tarjeta"><h3>Dónde estuvo instalado</h3>${d.instalaciones.length ? `<table class="tabla compacta"><tbody>${d.instalaciones.map(i => `<tr class="clic" data-tag="${esc(i.tid)}">
        <td class="mono">${esc(i.tag)}<div class="nota">${esc(i.central)}</div></td><td>${fechaCorta(i.desde)}</td><td>${i.hasta ? fechaCorta(i.hasta) : '<span class="pill ok">Actual</span>'}</td></tr>`).join('')}</tbody></table>`
        : '<p class="nota">Nunca se instaló en un tag (sensor libre).</p>'}</div>
    </div>
    <div class="tarjeta"><h3>Pruebas de este sensor</h3>${tablaPruebasServ(d.pruebas)}</div>`;
  $('fsEditar').onclick = () => formSensor(s, () => mostrarPagina());
  $('fsEtiqueta').onclick = () => etiquetaDeSensor($('fsEtiqueta'), s, d.instalaciones, d.pruebas);
  enlazarPruebasServ(v);
  v.querySelectorAll('tr[data-tag]').forEach(tr => tr.onclick = () => irA('#/tags/' + enc(tr.dataset.tag)));
}

/* ---------- Arranque: página inicial (si hay una prueba en curso, va directo a Prueba) ---------- */
// Arranca cuando ya se cargaron todos los scripts (preparar.js define la página Preparar y la franja del trabajo).
document.addEventListener('DOMContentLoaded', function arrancar() {
  aplicarAvanzado(); setInterval(aplicarAvanzado, 2000);
  if (!location.hash || location.hash === '#' || location.hash === '#/') {
    const esperar = setInterval(() => { if (estado) { clearInterval(esperar); location.replace(estado.barrido?.activo ? '#/prueba' : '#/inicio'); mostrarPagina(); } }, 200);
  } else mostrarPagina();
});
