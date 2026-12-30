// TRAZA · modal de novedades de la sincronización con HISTORIAN03 (30-12-2026).
// «Sincronizar ahora»: el modal aparece siempre y dice si hubo cambios o no. Lecturas automáticas: aparece solo si hubo cambios.
// Muestra por tipo (nuevos, eliminados, renombrados, posibles renombres, cambios) los primeros 10 tags con antes → después y lo que
// llegó a Temperatura y Presión. Es solo informativo: los tags no son enlaces (decisión del 30-12-2026). «Cerrar», ✕ o Esc solo quitan
// el aviso a esta persona: no marcan las alertas como revisadas (eso se hace en «Cambios y alertas», al que lleva el botón filtrado por
// esas lecturas). La Estación tiene una copia de cuerpoNovedades() en su app.js: si se cambia aquí, cambiarla allá también.
import { esc, fecha, icono } from "./comun.js";

const TIPOS = {
  alta: ["Tags nuevos", "bien"], baja: ["Tags eliminados", "g-critica"], renombre: ["Renombrados", "g-taller"],
  posible_renombre: ["Posibles renombres", "g-taller"], configuracion: ["Cambios de configuración", "g-media"], adquisicion: ["Cambios de adquisición", "g-media"],
};
// Los campos que importan al técnico; los demás, con «Ver todos los campos».
const CAMPOS = { Description: "Descripción", Unit: "Unidad", MinEU: "Mín. EU", MaxEU: "Máx. EU", TopicKey: "Topic", nombre: "Nombre" };
const POR_TIPO = 10;

/* El contenido del modal (sin el marco). d: lo que devuelve /api/historian/novedades; extra: { error, mensaje, copias, local }. */
export function cuerpoNovedades(d, extra = {}, f = { esc, fecha }) {
  const e = f.esc;
  const nombreCopia = n => /presi/i.test(n) ? "Presión" : /temperatura/i.test(n) ? "Temperatura" : n;
  const cambio = c => `<div class="nov-cambio${CAMPOS[c.campo] ? "" : " nov-otro"}"><span>${e(CAMPOS[c.campo] || c.campo)}</span>: <del>${e(c.antes == null || c.antes === "" ? "(vacío)" : c.antes)}</del> → <ins>${e(c.despues == null || c.despues === "" ? "(vacío)" : c.despues)}</ins></div>`;
  const tag = it => `<b class="mono">${e(it.nombre || it.tid || "")}</b>${it.central ? ` <span class="tenue">· ${e(it.central)}</span>` : ""}`;
  const item = (tipo, it) => {
    if (tipo === "posible_renombre")
      return `<li><span class="tenue">Desaparecen:</span> ${(it.desaparecen || []).map(x => `<span class="mono">${e(x.nombre)}</span>`).join(", ") || "—"}
        <br><span class="tenue">Aparecen:</span> ${(it.aparecen || []).map(x => `<span class="mono">${e(x.nombre)}</span>`).join(", ") || "—"}</li>`;
    if (tipo === "renombre") return `<li><del class="mono">${e(it.antes || "")}</del> → ${tag(it)}</li>`;
    if (!it.tid && it.nota) return `<li><b>${e(it.grupo || "")}</b> <span class="tenue">· ${e(it.nota)}</span>${(it.cambios || []).map(cambio).join("")}</li>`;
    return `<li>${tag(it)}${it.descripcion ? ` <span class="tenue">· ${e(it.descripcion)}</span>` : ""}${it.nota ? ` <span class="tenue">· ${e(it.nota)}</span>` : ""}${(it.cambios || []).map(cambio).join("")}</li>`;
  };
  const relevante = it => !it.tid || !(it.cambios || []).length || it.cambios.some(c => CAMPOS[c.campo]);   // los cambios de topic, IOServer o nodo, siempre
  const camposOtros = l => { const s = [...new Set(l.flatMap(it => (it.cambios || []).map(c => c.campo)))]; return s.slice(0, 4).join(", ") + (s.length > 4 ? "…" : ""); };
  const grupos = d?.grupos || [];
  const copias = (extra.copias || d?.copias || []).filter(c => c.nuevos || c.fuera || c.ok === false);
  const hay = d?.hay_cambios || copias.some(c => c.nuevos || c.fuera) || extra.local?.nuevos || extra.local?.fuera;
  const otros = grupos.some(g => g.items.some(it => (it.cambios || []).some(c => !CAMPOS[c.campo])));
  const lecturas = d?.corridas || [];
  return `
    ${extra.error ? `<div class="nov-msj error">${e(extra.error)}</div>` : ""}
    ${extra.mensaje ? `<div class="nov-msj">${e(extra.mensaje)}</div>` : ""}
    ${!extra.error ? `<div class="nov-resumen ${hay ? "" : "sin"}">${hay ? `<b>Hubo cambios en HISTORIAN03.</b>` : "<b>Sin cambios:</b> no hay tags nuevos, eliminados, renombrados ni cambios de configuración."}
      ${lecturas.length ? `<span class="tenue">${lecturas.length === 1 ? `Lectura del ${f.fecha(lecturas[0].fin || lecturas[0].inicio)}${lecturas[0].por ? " · " + e(lecturas[0].por) : ""}`
        : `${lecturas.length} lecturas, del ${f.fecha(lecturas.at(-1).inicio)} al ${f.fecha(lecturas[0].fin || lecturas[0].inicio)}`}</span>` : ""}</div>` : ""}
    ${grupos.length ? `<div class="nov-cuentas">${grupos.map(g => `<span class="chip ${(TIPOS[g.tipo] || [])[1] || ""}">${e((TIPOS[g.tipo] || [g.tipo])[0])} <b>${g.cantidad}</b></span>`).join("")}</div>` : ""}
    ${grupos.map(g => {
      // Primero los tags con cambios en los campos importantes; los que solo cambiaron otros campos, con «Ver todos los campos».
      const rel = g.items.filter(relevante), otr = g.items.filter(it => !relevante(it));
      const nRel = g.relevantes ?? rel.length, nOtr = g.cantidad - nRel;
      const mas = nRel - Math.min(rel.length, POR_TIPO);
      return `<section class="nov-grupo"><h4>${e((TIPOS[g.tipo] || [g.tipo])[0])} <span class="tenue">(${g.cantidad})</span></h4>
      <ul>${rel.slice(0, POR_TIPO).map(it => item(g.tipo, it)).join("")}${otr.slice(0, POR_TIPO).map(it => item(g.tipo, it).replace("<li>", '<li class="nov-otro">')).join("")}</ul>
      ${mas > 0 ? `<div class="tenue">… y ${mas} más${extra.enlace ? " en «Cambios y alertas»" : ""}.</div>` : ""}
      ${nOtr > 0 ? `<div class="tenue">${nRel ? "Además, " : ""}${nOtr} tag${nOtr === 1 ? "" : "s"} con cambios solo en otros campos (${e(camposOtros(otr))}).</div>` : ""}</section>`;
    }).join("")}
    ${otros ? `<label class="nov-todos"><input type="checkbox" data-nov-todos> Ver todos los campos que cambiaron</label>` : ""}
    ${copias.length ? `<section class="nov-grupo"><h4>Temperatura y Presión</h4><ul>${copias.map(c => `<li><b>${e(nombreCopia(c.nombre))}</b>:
      ${c.ok === false && !c.nuevos && !c.fuera ? "no se pudo actualizar" : [c.nuevos ? `${c.nuevos} tag${c.nuevos === 1 ? "" : "s"} nuevo${c.nuevos === 1 ? "" : "s"} en su lista` : "",
        c.fuera ? `${c.fuera} tag${c.fuera === 1 ? "" : "s"} salió de su lista` : ""].filter(Boolean).join(" · ")}</li>`).join("")}</ul></section>` : ""}
  `;
}

/* Abre el modal. d: novedades; extra: ver cuerpoNovedades; alCerrar: se llama al cerrarlo («Cerrar», ✕, Esc o «Ver en «Cambios y
   alertas»»): esa lectura queda vista para esta persona y el aviso no vuelve a salir solo. Clic fuera no lo cierra (sin cierres por error). */
export function abrirNovedades(d, extra = {}, alCerrar = null) {
  const previo = document.querySelector("#nov-modal"); previo?.soltar?.(); previo?.remove();   // si reemplaza a otro aviso, suelta también su Esc
  const ids = (d?.corridas || []).map(c => c.id);
  const m = document.createElement("div");
  m.className = "modal"; m.id = "nov-modal";
  m.innerHTML = `<div class="caja-modal nov-caja" role="dialog" aria-modal="true" aria-label="Novedades de la sincronización">
    <header><b>${extra.titulo || "Sincronización con HISTORIAN03"}</b><button class="boton-icono" type="button" data-x aria-label="Cerrar" title="Cerrar (Esc)">${icono("cerrar")}</button></header>
    <div class="nov-cuerpo">${cuerpoNovedades(d, { ...extra, enlace: true })}</div>
    <footer class="nov-pie">${d?.hay_cambios && ids.length ? `<a class="boton" href="#/alertas?corrida=${ids.join(",")}" data-ir>Ver en «Cambios y alertas»</a>` : ""}
      <button class="boton primario" type="button" data-ok>Cerrar</button></footer></div>`;
  document.body.append(m);
  const cerrar = () => { if (!m.isConnected) return; m.remove(); removeEventListener("keydown", tecla, true); alCerrar?.(); };
  const tecla = ev => { if (ev.key === "Escape" && m.isConnected) { ev.stopImmediatePropagation(); cerrar(); } };
  m.soltar = () => removeEventListener("keydown", tecla, true);
  addEventListener("keydown", tecla, true);
  m.querySelector("[data-x]").onclick = cerrar;
  m.querySelector("[data-ok]").onclick = cerrar;
  m.querySelector("[data-ir]")?.addEventListener("click", cerrar);
  m.querySelector("[data-nov-todos]")?.addEventListener("change", ev => m.querySelector(".nov-cuerpo").classList.toggle("nov-ver-todos", ev.target.checked));
  m.querySelector("[data-ok]").focus();
}
