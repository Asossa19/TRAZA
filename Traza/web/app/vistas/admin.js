// TRAZA · vista Administración: usuarios y permisos (lista central), revisiones de HISTORIAN03 (con «Revisar ahora») y bitácora de consultas.
// La lista de seguimiento pasó a Gráficas en T4.
import { $, esc, fmt, fecha, hace, api, icono, avisar } from "../comun.js";

const SECCIONES = [["usuarios", "Usuarios y permisos"], ["revisiones", "Revisiones"], ["bitacora", "Bitácora de consultas"]];
let raiz, seccion, sondeo, soloErrores = false;

export default {
  async entrar(cont, params) {
    raiz = cont; seccion = SECCIONES.some(([s]) => s === params.get("s")) ? params.get("s") : "usuarios";
    raiz.innerHTML = `<div class="segmentos grande" id="ad-sec" role="tablist">${SECCIONES.map(([s, n]) => `<button type="button" role="tab" data-s="${s}">${n}</button>`).join("")}</div><div id="ad-cuerpo"></div>`;
    raiz.querySelectorAll("#ad-sec button").forEach(b => b.onclick = () => { seccion = b.dataset.s; mostrar(); });
    await mostrar();
  },
  salir() { clearTimeout(sondeo); },
};

async function mostrar() {
  clearTimeout(sondeo);
  history.replaceState(null, "", "#/admin" + (seccion !== "usuarios" ? "?s=" + seccion : ""));
  raiz.querySelectorAll("#ad-sec button").forEach(b => b.setAttribute("aria-selected", b.dataset.s === seccion));
  const c = $("#ad-cuerpo", raiz);
  c.innerHTML = '<div class="cargando">Cargando…</div>';
  try { await ({ usuarios, revisiones, bitacora })[seccion](c); }
  catch (e) { c.innerHTML = `<div class="aviso">${esc(e.message)}</div>`; }
}

/* ---------------- Revisiones ---------------- */
const chipRes = r => r === "ok" ? '<span class="chip bien">correcta</span>' : r === "error" ? '<span class="chip g-critica">error</span>' : r === "en_curso" ? '<span class="chip g-media">en curso…</span>' : r ? `<span class="chip">${esc(r)}</span>` : '<span class="chip">nunca</span>';

async function revisiones(c) {
  const [e, corridas] = await Promise.all([api("/api/catalogo/estado"), api("/api/catalogo/corridas?limite=20")]);
  const hi = e.historian, t = e.totales || {};
  const tarjeta = (titulo, tarea, enCurso, boton, texto) => {
    const proxima = tarea?.ultimo_ok ? new Date(new Date(tarea.ultimo_ok).getTime() + 24 * 3600e3) : null;
    return `<div class="tarjeta tarea"><h2>${titulo}<span class="acciones">${boton}</span></h2>
      <dl class="dl"><dt>Estado</dt><dd>${enCurso ? chipRes("en_curso") : chipRes(tarea?.resultado)}</dd>
        <dt>Última correcta</dt><dd>${fecha(tarea?.ultimo_ok)} <span class="tenue">${tarea?.ultimo_ok ? hace(tarea.ultimo_ok) : ""}</span></dd>
        <dt>Resultado</dt><dd class="suave">${esc(tarea?.mensaje || "—")}</dd>
        <dt>Próxima</dt><dd class="suave">${!hi.activo ? "Lectura de HISTORIAN03 desactivada" : proxima && proxima > new Date() ? fecha(proxima.toISOString()) : `en cuanto HISTORIAN03 responda (se prueba cada ${hi.revisarCadaMin} min)`}</dd></dl>
      ${texto ? `<p class="tenue" style="margin:8px 0 0">${texto}</p>` : ""}</div>`;
  };
  const btn = (id, txt, deshabilitar) => `<button class="boton" id="${id}" type="button" ${deshabilitar ? "disabled" : ""}>${icono("refrescar")} ${txt}</button>`;
  const ocupado = hi.revisionEnCurso || hi.saludEnCurso;
  c.innerHTML = `
    <div class="estado-hist ${hi.activo ? "" : "apagado"}">
      <span class="punto" style="background:${hi.activo ? (hi.pausaHasta ? "var(--alta)" : "var(--bien)") : "var(--tinta-3)"}"></span>
      <div><b>${esc(hi.origen)}</b> · solo lectura, a través del gobernador ${hi.activo ? "" : '· <b>lectura desactivada</b> (instancia de desarrollo o «Historian:Activo = false»)'}
        ${hi.pausaHasta ? `<div class="suave">Consultas en pausa hasta ${fecha(hi.pausaHasta)} (3 fallas seguidas).</div>` : ""}
        ${hi.lento ? '<div class="suave">HISTORIAN03 responde lento: las tareas alargan sus pausas.</div>' : ""}</div>
    </div>
    <div class="rejilla-tareas">
      ${tarjeta("Revisión de configuración", e.tarea, hi.revisionEnCurso, btn("ad-rev", "Revisar ahora", ocupado || !hi.activo), "Lee la configuración de todos los tags, topics e IOServers una vez al día, y alerta altas, bajas, renombres y cambios.")}
      ${tarjeta("Salud de los datos", e.tareaSalud, hi.saludEnCurso, btn("ad-sal", "Revisar salud ahora", ocupado || !hi.activo), `Analógicos: calidad y ${hi.plazoHoras} h sin cambios; discretos y textos: solo calidad. ${fmt(t.excepciones)} tags con excepción.`)}
      ${tarjeta("Copia de seguimiento", e.tareaSeguimiento, false, btn("ad-seg", "Copiar ahora", !hi.activo), `${fmt(t.seguimiento)} tags en la lista${t.pedidos_pendientes ? ` · ${fmt(t.pedidos_pendientes)} pedidos de rangos largos en cola` : ""}.`)}
    </div>
    <div class="tarjeta"><h2>Últimas revisiones</h2>
      ${corridas.length ? `<table class="tabla"><thead><tr><th>N.º</th><th>Tarea</th><th>Inicio</th><th>Duración</th><th>Resultado</th><th>Pedida por</th><th>Detalle</th></tr></thead><tbody>
        ${corridas.map(x => `<tr><td class="tenue">${x.id}</td><td>${({ salud_datos: "Salud", revision_configuracion: "Configuración", copia_seguimiento: "Seguimiento" })[x.tarea] || esc(x.tarea)}</td>
          <td>${fecha(x.inicio)}</td><td>${x.fin ? Math.round((new Date(x.fin) - new Date(x.inicio)) / 1000) + " s" : "—"}</td>
          <td>${chipRes(x.resultado)}${x.linea_base ? ' <span class="chip">línea base</span>' : ""}</td><td class="suave">${esc(x.por || "")}</td><td class="suave">${esc(x.mensaje || "")}</td></tr>`).join("")}
        </tbody></table>` : '<div class="vacio">Todavía no hay revisiones.</div>'}</div>`;
  const lanzar = (id, url, msg) => { const b = $("#" + id, c); if (b) b.onclick = async () => {
    b.disabled = true;
    try { await api(url, { metodo: "POST" }); avisar(msg); setTimeout(mostrar, 1500); } catch (er) { b.disabled = false; avisar(er.message, "error"); }
  }; };
  lanzar("ad-rev", "/api/catalogo/revision", "Revisión de configuración iniciada: toma alrededor de un minuto.");
  lanzar("ad-sal", "/api/catalogo/salud", "Revisión de salud iniciada: toma unos 2 minutos (lotes con pausa).");
  lanzar("ad-seg", "/api/seguimiento/copiar", "Copia de seguimiento iniciada: un día por consulta, con 10 s de pausa.");
  if (ocupado) sondeo = setTimeout(mostrar, 5000);
}

/* ---------------- Bitácora de consultas ---------------- */
async function bitacora(c) {
  const lista = await api("/api/catalogo/consultas?limite=300");
  const pintar = () => {
    const filas = soloErrores ? lista.filter(x => x.resultado !== "ok") : lista;
    $("#bt-tabla", c).innerHTML = filas.length ? `<table class="tabla"><thead><tr><th>Inicio</th><th>Plantilla</th><th>Origen</th><th>Detalle</th><th>Filas</th><th>ms</th><th>Resultado</th></tr></thead><tbody>
      ${filas.map(x => `<tr><td class="tenue" style="white-space:nowrap">${fecha(x.inicio)}</td><td class="mono">${esc(x.plantilla)}</td><td>${esc(x.origen)}</td>
        <td class="suave">${esc(x.detalle || "")}</td><td>${esc(x.filas ?? "")}</td><td>${fmt(x.duracion_ms)}</td>
        <td>${chipRes(x.resultado)}${x.error ? `<div class="desc">${esc(x.error)}</div>` : ""}</td></tr>`).join("")}</tbody></table>`
      : '<div class="vacio">Sin consultas en esta vista.</div>';
  };
  c.innerHTML = `<div class="tarjeta"><h2>Bitácora de consultas a HISTORIAN03
      <span class="acciones"><label class="suave"><input type="checkbox" id="bt-err" ${soloErrores ? "checked" : ""}> Solo las que fallaron</label></span></h2>
    <p class="suave" style="margin-top:-4px">Cada consulta que TRAZA hizo a HISTORIAN03 a través del gobernador: solo SELECT, 2 a la vez como máximo, 30 s de límite. Se muestran las últimas ${fmt(lista.length)}.</p>
    <div id="bt-tabla"></div></div>`;
  $("#bt-err", c).onchange = e => { soloErrores = e.target.checked; pintar(); };
  pintar();
}

/* ---------------- Usuarios y permisos (lista central, 25-11-2026) ----------------
   Un solo lugar para los perfiles de TRAZA, Calibraciones y el Taller. Dos perfiles: Administrador (todo, aprueba pruebas
   en Calibraciones) y Técnico (Calibraciones y Taller, sin aprobar). Cualquier otra cuenta del dominio entra solo al Taller.
   El perfil efectivo es el mayor entre esta lista y el grupo de Active Directory, si se configuró. */
const PERFILES = [["administrador", "Administrador"], ["tecnico", "Técnico"], ["ninguno", "Sin perfil (solo Taller)"]];
const NOMBRE = Object.fromEntries(PERFILES);
const RANGO = { administrador: 2, tecnico: 1, ninguno: 0 };
const chipPerfil = p => p === "administrador" ? '<span class="chip nuevo">Administrador</span>' : p === "tecnico" ? '<span class="chip g-baja">Técnico</span>' : '<span class="chip">Sin perfil</span>';
let filtroUsuarios = "";

async function usuarios(c) {
  const [yo, d] = await Promise.all([api("/api/portal"), api("/api/acceso")]);
  const personas = d.personas || [], cambios = d.cambios || [], g = d.grupos || {};
  const conGrupo = p => p.perfil_grupo && p.perfil_grupo !== "ninguno";
  const efectivo = p => p.owner ? "administrador" : (RANGO[p.perfil_grupo] || 0) > (RANGO[p.perfil] || 0) ? p.perfil_grupo : p.perfil;
  const cuantos = n => personas.filter(p => efectivo(p) === n).length;
  // Qué puede cambiar quien mira: solo el Owner da o quita Administrador; nadie se cambia a sí mismo ni al Owner.
  const editable = p => !p.owner && p.cuenta !== yo.cuenta && (yo.owner || p.perfil !== "administrador");
  c.innerHTML = `
    <div class="kpis">
      <div class="kpi" style="--k:var(--acento)"><div class="et">Administradores</div><div class="n">${fmt(cuantos("administrador"))}</div><div class="pie-k">Todo TRAZA; aprueban en Calibraciones</div></div>
      <div class="kpi" style="--k:var(--baja)"><div class="et">Técnicos</div><div class="n">${fmt(cuantos("tecnico"))}</div><div class="pie-k">Calibraciones y Taller, sin aprobar</div></div>
      <div class="kpi" style="--k:var(--tinta-3)"><div class="et">Cuentas registradas</div><div class="n">${fmt(personas.length)}</div><div class="pie-k">Sin perfil: solo el Taller de nombres</div></div>
    </div>
    <div class="tarjeta"><h2>Usuarios y permisos<span class="acciones"><input class="campo" id="us-q" placeholder="Filtrar por nombre o cuenta" value="${esc(filtroUsuarios)}" autocomplete="off" spellcheck="false"></span></h2>
      <p class="suave" style="margin-top:-4px">Se entra con la cuenta de Windows, sin contraseñas propias. Este perfil vale para todo TRAZA, Calibraciones (y su Estación) y el Taller de nombres.
        ${yo.owner ? "" : "Solo el Owner da o quita el perfil de Administrador."}</p>
      <div id="us-tabla"></div>
      <form class="form-vista" id="us-form" style="margin-top:12px" novalidate>
        <input class="campo" name="cuenta" placeholder="Cuenta de Windows (p. ej. jperez)" autocomplete="off" spellcheck="false">
        <select class="campo" name="perfil">${PERFILES.filter(([v]) => v !== "ninguno" && (yo.owner || v !== "administrador")).map(([v, n]) => `<option value="${v}" ${v === "tecnico" ? "selected" : ""}>${n}</option>`).join("")}</select>
        <span class="error oculto"></span><button class="boton primario" type="submit">${icono("mas")} Dar perfil</button></form>
      <p class="tenue" style="margin:8px 0 0;font-size:12px">Puede dar el perfil antes de que la persona entre por primera vez; su nombre aparece cuando entre.</p></div>
    <div class="rejilla-sit" style="margin-top:16px">
      <div class="tarjeta"><h2>Grupos de Active Directory</h2>
        <dl class="dl"><dt>Administradores</dt><dd>${g.administradores ? `<span class="mono">${esc(g.administradores)}</span>` : '<span class="tenue">Sin configurar</span>'}</dd>
          <dt>Técnicos</dt><dd>${g.tecnicos ? `<span class="mono">${esc(g.tecnicos)}</span>` : '<span class="tenue">Sin configurar</span>'}</dd></dl>
        <p class="tenue" style="margin:10px 0 0;font-size:12.5px">Opcional. Si TI crea un grupo del dominio para TRAZA, se anota en <span class="mono">appsettings.Produccion.json</span>,
          sección <span class="mono">Acceso</span> (<span class="mono">GrupoAdministradores</span>, <span class="mono">GrupoTecnicos</span>), y sus miembros reciben el perfil sin anotarlos aquí.
          Gana el perfil mayor entre el grupo y esta lista.</p>
        <h3 class="sub-h">Owner</h3>
        <div class="lista-nodos">${(d.owners || []).map(o => `<span class="enlace-nodo">${icono("admin")} ${esc(o)} <span class="tenue">· en la configuración del servidor</span></span>`).join("") || '<span class="tenue">Ninguno configurado.</span>'}</div></div>
      <div class="tarjeta"><h2>Bitácora de cambios</h2>
        ${cambios.length ? `<table class="tabla"><thead><tr><th>Cuándo</th><th>Cuenta</th><th>Cambio</th><th>Por</th></tr></thead><tbody>
          ${cambios.map(x => `<tr><td class="tenue" style="white-space:nowrap">${fecha(x.cuando)}</td><td class="mono">${esc(x.cuenta)}</td>
            <td>${x.antes ? esc(NOMBRE[x.antes] || x.antes) + " → " : ""}<b>${esc(NOMBRE[x.despues] || x.despues || "")}</b>${x.nota ? `<div class="desc">${esc(x.nota)}</div>` : ""}</td>
            <td class="suave">${esc(x.por || "")}</td></tr>`).join("")}</tbody></table>` : '<div class="vacio">Sin cambios todavía.</div>'}</div>
    </div>`;

  const cambiar = async (cta, perfil, msg) => {
    await api("/api/acceso/" + encodeURIComponent(cta), { metodo: "PUT", cuerpo: { perfil } });
    avisar(msg); mostrar();
  };
  const origen = p => [
    p.owner ? '<span class="chip nuevo">Owner</span>' : "",
    !p.owner && p.perfil !== "ninguno" ? '<span class="chip">lista de TRAZA</span>' : "",
    conGrupo(p) ? `<span class="chip g-taller">grupo AD: ${esc(NOMBRE[p.perfil_grupo] || p.perfil_grupo)}</span>` : "",
    !p.owner && p.perfil === "ninguno" && !conGrupo(p) ? '<span class="tenue">cuenta del dominio</span>' : ""].join(" ");
  const pintar = () => {
    const q = filtroUsuarios.toLowerCase();
    const lista = personas.filter(p => !q || `${p.nombre || ""} ${p.cuenta} ${p.correo || ""}`.toLowerCase().includes(q));
    $("#us-tabla", c).innerHTML = lista.length ? `<table class="tabla"><thead><tr><th>Persona</th><th>Perfil</th><th>Origen</th><th>Último ingreso</th></tr></thead><tbody>
      ${lista.map(p => `<tr><td><b>${esc(p.nombre || p.cuenta)}</b>${p.cuenta === yo.cuenta ? ' <span class="chip nuevo">usted</span>' : ""}<div class="desc mono">${esc(p.cuenta)}${p.correo ? " · " + esc(p.correo) : ""}</div></td>
        <td>${editable(p) ? `<select class="campo" data-cuenta="${esc(p.cuenta)}" aria-label="Perfil de ${esc(p.nombre || p.cuenta)}">${PERFILES.map(([v, n]) =>
            `<option value="${v}" ${v === p.perfil ? "selected" : ""} ${v === "administrador" && !yo.owner ? "disabled" : ""}>${n}</option>`).join("")}</select>` : chipPerfil(efectivo(p))}</td>
        <td>${origen(p)}</td>
        <td class="suave" style="white-space:nowrap">${p.ultimo_ingreso ? `${fecha(p.ultimo_ingreso)} <span class="tenue">${hace(p.ultimo_ingreso)}</span>` : '<span class="tenue">todavía no entra</span>'}</td></tr>`).join("")}
      </tbody></table>` : '<div class="vacio">Nadie coincide con el filtro.</div>';
    c.querySelectorAll("select[data-cuenta]").forEach(s => s.onchange = async () => {
      const p = personas.find(x => x.cuenta === s.dataset.cuenta);
      try { await cambiar(p.cuenta, s.value, `${p.nombre || p.cuenta}: ${NOMBRE[s.value]}.`); }
      catch (e) { avisar(e.message, "error"); s.value = p.perfil; }
    });
  };
  $("#us-q", c).oninput = e => { filtroUsuarios = e.target.value; pintar(); };
  pintar();
  const f = $("#us-form", c);
  f.onsubmit = async e => {
    e.preventDefault();
    const err = $(".error", f), mal = m => { err.textContent = m; err.classList.remove("oculto"); };
    let v = f.cuenta.value.trim().toLowerCase(); v = v.slice(v.lastIndexOf("\\") + 1); if (v.includes("@")) v = v.slice(0, v.indexOf("@"));   // acepta DOMINIO\cuenta o el correo
    if (!/^[a-z0-9._-]{2,64}$/.test(v)) return mal("Escriba una cuenta de Windows válida.");
    const ya = personas.find(p => p.cuenta.toLowerCase() === v);
    if (ya && ya.perfil === f.perfil.value) return mal(`${ya.nombre || v} ya tiene ese perfil.`);
    try { await cambiar(v, f.perfil.value, `${v}: ${NOMBRE[f.perfil.value]}.`); } catch (er) { mal(er.message); }
  };
}
