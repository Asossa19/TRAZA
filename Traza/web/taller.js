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

    /* Diseño de TRAZA dentro del portal (16-12-2026): la paleta, los recuadros y las tablas del resto de las pantallas.
       Solo apariencia: la lógica y el documento original no cambian. */
    html.embebido-traza[data-theme="light"], html.embebido-traza:not([data-theme="dark"]) {
      --ink: #13262b; --ink-2: #4b5f64; --ink-3: #7d8e92; --canvas: #f3f6f6; --paper: #ffffff; --line: #dfe6e6; --tint: #f8fafa;
      --heading: #13262b; --brand: #00766f; --brand-deep: #005a55; --brand-text: #00766f; --link: #00766f; --accent: #00766f; --stripe: transparent;
    }
    html.embebido-traza[data-theme="dark"] {
      --ink: #e3ecec; --ink-2: #a9bbbe; --ink-3: #7a8f93; --canvas: #0d1517; --paper: #141f22; --line: #24353a; --tint: #182528;
      --heading: #e3ecec; --brand: #3cc3b1; --brand-deep: #1d6f66; --brand-text: #3cc3b1; --link: #6fd8c9; --accent: #3cc3b1; --stripe: transparent;
    }
    html.embebido-traza, html.embebido-traza body { background: var(--canvas) !important; font-family: "Segoe UI", system-ui, sans-serif; }
    .embebido-traza .appbar, .embebido-traza .tab-hero, .embebido-traza .foot, .embebido-traza .sec-head .num { display: none !important; }
    .embebido-traza main#main { padding-top: 18px !important; }
    .embebido-traza .tab-body { max-width: none !important; padding: 0 24px 24px !important; }
    .embebido-traza .sec { background: var(--paper) !important; border: 1px solid var(--line) !important; border-radius: 12px !important;
      box-shadow: none !important; padding: 16px 20px !important; margin-bottom: 16px !important; }
    .embebido-traza .sec-head { margin: 0 0 10px !important; padding: 0 !important; border: 0 !important; }
    .embebido-traza .sec h2 { font-size: 16px !important; font-weight: 700 !important; letter-spacing: 0 !important; margin: 0 !important; color: var(--ink) !important; }
    .embebido-traza .sec h3 { font-size: 14px !important; letter-spacing: 0 !important; }
    .embebido-traza .doc-taller { background: var(--paper); border: 1px solid var(--line); border-radius: 12px; padding: 12px 20px; margin-bottom: 16px; }
    .embebido-traza table thead th, .embebido-traza table thead td, .embebido-traza .dz-vt thead tr, .embebido-traza .dz-vt thead th {
      background: var(--tint) !important; color: var(--ink-3) !important; font-weight: 600 !important; font-size: 12px !important;
      text-transform: none !important; letter-spacing: 0 !important; border-bottom: 1px solid var(--line) !important; }
    .embebido-traza table td { border-color: var(--line) !important; }
    .embebido-traza .btn, .embebido-traza button.btn { border-radius: 8px !important; border-color: var(--line) !important; font-weight: 600; }
    .embebido-traza .btn.pri { background: var(--brand) !important; border-color: var(--brand) !important; color: #fff !important; }
    html.embebido-traza[data-theme="dark"] .btn.pri { color: #0d1517 !important; }
    .embebido-traza .in, .embebido-traza input, .embebido-traza select, .embebido-traza textarea { border-radius: 8px; }
    /* Pestañas del Taller (16-12-2026), como las de las herramientas de TRAZA: una sección a la vez. */
    .taller-pest { display: inline-flex; flex-wrap: wrap; border: 1px solid var(--line); border-radius: 10px; overflow: hidden; margin: 0 0 16px; background: var(--paper); }
    .taller-pest button { border: 0; border-right: 1px solid var(--line); background: transparent; color: var(--ink-2); padding: 9px 16px; font: 600 13px "Segoe UI", system-ui, sans-serif; cursor: pointer; }
    .taller-pest button:last-child { border-right: 0; }
    .taller-pest button:hover { color: var(--ink); background: var(--tint); }
    .taller-pest button.activa { color: var(--brand); background: color-mix(in srgb, var(--brand) 14%, transparent); }
    .taller-oculta { display: none !important; }
    .taller-fila { display: flex; align-items: flex-start; gap: 12px; margin: 0 0 16px; } .taller-fila .taller-pest { margin: 0; } .taller-fila #pmenu { margin-left: auto; }
    @media print { .taller-pest { display: none; } .taller-oculta { display: block !important; } }
  </style>`);

  // 5) Pestañas: «Estructura y diccionarios», «Clasificar los tags», «Revisión de cambios» (solo admins) y «Documentación».
  function armarPestanas() {
    const body = document.querySelector("#disenador .tab-body");
    if (!body || body.querySelector(".taller-pest")) return;
    const doc = body.querySelector(".doc-taller");
    const secs = [...body.querySelectorAll(":scope > .sec")].filter(s => getComputedStyle(s).display !== "none");
    if (!secs.length) return;
    const items = secs.map(s => ({ el: s, nombre: s.querySelector("h2")?.textContent.trim() || "Sección" }));
    if (doc) items.push({ el: doc, nombre: "Documentación" });
    const barra = document.createElement("nav"); barra.className = "taller-pest no-print"; barra.setAttribute("role", "tablist");
    barra.innerHTML = items.map((x, i) => `<button type="button" role="tab" data-i="${i}">${x.nombre}</button>`).join("");
    // Fila de pestañas con «Imprimir» a la derecha (el menú original estaba en la barra de arriba, que dentro de TRAZA no se muestra).
    const fila = document.createElement("div"); fila.className = "taller-fila no-print";
    fila.appendChild(barra);
    const pm = document.getElementById("pmenu"); if (pm) fila.appendChild(pm);
    body.insertBefore(fila, body.firstChild);
    const mostrar = i => {
      i = Math.max(0, Math.min(items.length - 1, i | 0));
      items.forEach((x, k) => x.el.classList.toggle("taller-oculta", k !== i));
      barra.querySelectorAll("button").forEach((b, k) => { b.classList.toggle("activa", k === i); b.setAttribute("aria-selected", k === i); });
      try { localStorage.setItem("taller-pestana", items[i].nombre); } catch { }
      window.dispatchEvent(new Event("resize"));   // árboles y tablas que miden su tamaño al verse
    };
    barra.addEventListener("click", e => { const b = e.target.closest("button[data-i]"); if (b) mostrar(+b.dataset.i); });
    let guardada = -1; try { guardada = items.findIndex(x => x.nombre === localStorage.getItem("taller-pestana")); } catch { }
    mostrar(guardada >= 0 ? guardada : 0);
  }
  window.addEventListener("load", () => setTimeout(armarPestanas, 300));

  // 6) Los textos que nombran «la sección 7.1 / 7.2 / 7.3» (numeración del reporte, que ya no se ve) dicen el nombre de la pestaña.
  const NOMBRES = { "7.1": "«Estructura y diccionarios»", "7.2": "«Clasificar los tags»", "7.3": "«Revisión de cambios»" };
  const RX = /(la )?secci[oó]n (7\.[123])\b/g;
  const renombrar = raiz => {
    const w = document.createTreeWalker(raiz, NodeFilter.SHOW_TEXT);
    for (let nd; (nd = w.nextNode());) if (RX.test(nd.nodeValue)) { RX.lastIndex = 0; nd.nodeValue = nd.nodeValue.replace(RX, (_, la, k) => `${la ? "la pestaña " : "pestaña "}${NOMBRES[k]}`); }
  };
  window.addEventListener("load", () => {
    const d = document.getElementById("disenador"); if (!d) return;
    renombrar(d);
    new MutationObserver(ms => { for (const m of ms) for (const nd of m.addedNodes) if (nd.nodeType === 1) renombrar(nd); else if (nd.nodeType === 3 && RX.test(nd.nodeValue)) { RX.lastIndex = 0; renombrar(nd.parentNode); } })
      .observe(d, { childList: true, subtree: true });
  });

  // 4) Cada documento tiene «Volver al Taller» (cuando la página ya armó las pestañas).
  document.addEventListener("DOMContentLoaded", () => {
    document.title = "Taller de nombres · TRAZA";
    for (const sid of DOCS) {
      const s = document.getElementById(sid), b = s?.querySelector(".tab-body") || s;
      b?.insertAdjacentHTML("afterbegin", `<a class="volver-taller no-print" href="#disenador" data-go="disenador">← Volver al Taller de nombres</a>`);
    }
  });
})();
