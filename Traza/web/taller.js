/* TRAZA T5 · Taller de nombres aislado.
   El servidor agrega este archivo a la página del Taller (web/taller/…html) justo después de </main>, antes del código de la
   página, que arma las pestañas a partir de las <section class="tab">. Sin tocar ese código:
   - el Taller de nombres pasa a ser la única pestaña principal y la de inicio;
   - las demás secciones quedan como documentación del Taller: la base del renombre (nomenclatura actual, Propuestas 1 y 2,
     anexos) y la situación al 29-10-2026 en la que se basaron (resumen, arquitectura, centrales, diccionario, diagnóstico);
   - la documentación se abre desde una tarjeta dentro del Taller y cada documento tiene «Volver al Taller».
   Las secciones no se borran: su código las sigue llenando igual. */
(() => {
  "use strict";
  const BASE = [["nomenclatura", "Nomenclatura actual", "Cómo se construyen hoy los nombres y qué variantes conviven."],
    ["propuesta", "Propuesta 1 · Basada en normas", "Convención según normas internacionales y catálogos oficiales.", true],
    ["propuesta2", "Propuesta 2 · Patrón dominante", "Ordenar según el patrón que ya usa la mayoría, con el menor cambio.", true],
    ["anexos", "Anexos", "Metodología, reglas de clasificación, parámetros y glosario."]];
  const FOTO = [["resumen", "Resumen"], ["arquitectura", "Arquitectura"], ["centrales", "Centrales"], ["diccionario", "Diccionario de tags"], ["diagnostico", "Diagnóstico"]];
  const DOCS = [...BASE, ...FOTO].map(x => x[0]);
  const main = document.getElementById("main"), taller = document.getElementById("disenador");
  if (!main || !taller) return;

  // 0) Usuarios y tema centrales (25-11-2026). El perfil viene de TRAZA (Administración › Usuarios y permisos): el botón
  //    «Acceso» de la página ya no se usa. Dentro del portal (?embebido=1) el tema lo decide TRAZA (?tema= y mensajes).
  const q = new URLSearchParams(location.search), root = document.documentElement, embebido = q.get("embebido") === "1";
  const aTema = t => t === "oscuro" ? "dark" : t === "claro" ? "light" : null;
  if (aTema(q.get("tema"))) root.setAttribute("data-theme", aTema(q.get("tema")));   // antes del código de la página, que lo toma de aquí
  if (embebido) root.classList.add("embebido-traza");
  addEventListener("message", e => {
    if (e.origin !== location.origin || !e.data?.gestor || e.data.tipo !== "tema") return;
    const t = aTema(e.data.tema), b = document.getElementById("themeBtn");
    if (t && root.dataset.theme !== t) b ? b.click() : root.setAttribute("data-theme", t);   // el botón de la página repinta logos y gráficos
  });

  // 1) El Taller es la primera pestaña y la de inicio.
  main.prepend(taller);
  taller.dataset.tab = "Taller de nombres"; taller.dataset.title = "Taller de nombres";
  taller.dataset.sub = "Herramienta para diseñar la propuesta de nombres del renombre futuro: estructura y diccionarios, clasificación de cada tag y revisión de los cambios del equipo.";
  for (const id of DOCS) { const s = document.getElementById(id); if (s) s.dataset.doc = "1"; }
  const id = decodeURIComponent(location.hash.slice(1));
  if (!id || !document.getElementById(id) || !document.getElementById(id).matches("section.tab")) try { history.replaceState(null, "", "#disenador"); } catch (e) { }

  // 2) Tarjeta de documentación al inicio del Taller.
  const cuerpo = taller.querySelector(".tab-body");
  const enlace = ([sid, nombre, nota, adm]) => `<a href="#${sid}" data-go="${sid}" class="doc-taller-item${adm ? " adm-only" : ""}"${nota ? ` title="${nota}"` : ""}>${nombre}</a>`;
  cuerpo?.insertAdjacentHTML("afterbegin", `<div class="doc-taller no-print">
    <div class="doc-taller-t">Documentación</div>
    <div class="doc-taller-grupos">
      <div><span class="doc-taller-k">Base del renombre</span>${BASE.map(enlace).join("")}</div>
      <div><span class="doc-taller-k" title="La exportación en la que se basaron las propuestas. La situación actual está en TRAZA.">Situación al 29-10-2026</span>${FOTO.map(enlace).join("")}</div>
    </div></div>`);

  // 3) Estilos: la documentación no va en la barra de pestañas ni tiene paginador.
  document.head.insertAdjacentHTML("beforeend", `<style>
    ${DOCS.map(x => `#tab-${x}`).join(", ")} { display: none !important; }
    section.tab .pager, section.tab .tab-hero .eyebrow, section.tab .tab-hero .big { display: none !important; }
    .doc-taller { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 18px; margin: 0 0 18px; padding: 10px 14px; border: 1px solid var(--line); border-radius: 12px; background: var(--paper); }
    .doc-taller-t { font-weight: 700; font-size: 13px; }
    .doc-taller-grupos { display: flex; flex-wrap: wrap; gap: 8px 22px; }
    .doc-taller-grupos > div { display: flex; flex-wrap: wrap; align-items: center; gap: 6px; }
    .doc-taller-k { font-size: 11.5px; text-transform: uppercase; letter-spacing: .06em; opacity: .7; margin-right: 2px; }
    .doc-taller-item { display: inline-block; padding: 3px 10px; border: 1px solid var(--line); border-radius: 14px; text-decoration: none; color: inherit; font-size: 12.5px; }
    .doc-taller-item:hover { border-color: var(--brand); }
    .volver-taller { display: inline-flex; gap: 6px; align-items: center; margin: 0 0 12px; font-weight: 600; text-decoration: none; }
    @media print { .volver-taller { display: none; } }
    #roleBtn { display: none !important; }
    .embebido-traza #themeBtn, .embebido-traza .appbar .seg { display: none !important; }
  </style>`);

  // 4) Cada documento tiene «Volver al Taller» (cuando la página ya armó las pestañas).
  document.addEventListener("DOMContentLoaded", () => {
    document.title = "Taller de nombres · TRAZA";
    for (const sid of DOCS) {
      const s = document.getElementById(sid), b = s?.querySelector(".tab-body") || s;
      b?.insertAdjacentHTML("afterbegin", `<a class="volver-taller no-print" href="#disenador" data-go="disenador">← Volver al Taller de nombres</a>`);
    }
  });
})();
