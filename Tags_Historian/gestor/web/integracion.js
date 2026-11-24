// Gestor de Tags · conecta las pestañas "Catálogo vivo" y "Gráficas" con la página del reporte.
// - Carga cada pestaña la primera vez que se abre.
// - Les pasa el tema (claro u oscuro) del reporte y sus cambios.
// - Les avisa cuándo están visibles (las Gráficas pausan el tiempo real al cambiar de pestaña).
// - Atiende los saltos entre pestañas (p. ej. «Graficar» desde una ficha del catálogo).
// Barra de pestañas de arriba: cuando no caben todas, aparecen flechas ‹ ›, la rueda del mouse
// la desplaza de lado y la pestaña activa siempre queda a la vista.
(() => {
  const nav = document.getElementById("tabs");
  if (!nav) return;
  const flecha = (txt, lado) => {
    const b = document.createElement("button");
    b.type = "button"; b.className = "tabs-flecha"; b.textContent = txt; b.hidden = true;
    b.setAttribute("aria-label", lado < 0 ? "Ver pestañas anteriores" : "Ver más pestañas");
    b.addEventListener("click", () => nav.scrollBy({ left: lado * Math.max(120, nav.clientWidth * 0.7) }));
    return b;
  };
  const izq = flecha("‹", -1), der = flecha("›", 1);
  nav.before(izq); nav.after(der);
  function revisar() {
    const max = nav.scrollWidth - nav.clientWidth, x = nav.scrollLeft;
    const hayIzq = max > 2 && x > 2, hayDer = max > 2 && x < max - 2;
    nav.classList.toggle("mas-izq", hayIzq); nav.classList.toggle("mas-der", hayDer);
    // Las dos flechas se muestran siempre que las pestañas no quepan (así el ancho de la barra no cambia
    // al desplazarse); en el extremo, la flecha de ese lado queda apagada.
    izq.hidden = der.hidden = !(max > 2);
    izq.disabled = !hayIzq; der.disabled = !hayDer;
  }
  function verActiva() {
    const b = nav.querySelector('[aria-selected="true"]'); if (!b || !b.offsetWidth) return;
    const a = b.getBoundingClientRect().left - nav.getBoundingClientRect().left + nav.scrollLeft, margen = 40;
    if (a < nav.scrollLeft + margen) nav.scrollTo({ left: a - margen });
    else if (a + b.offsetWidth > nav.scrollLeft + nav.clientWidth - margen) nav.scrollTo({ left: a + b.offsetWidth - nav.clientWidth + margen });
  }
  const luego = f => setTimeout(() => { f(); revisar(); }, 30);
  nav.addEventListener("scroll", revisar, { passive: true });
  nav.addEventListener("wheel", e => {
    if (nav.scrollWidth <= nav.clientWidth || Math.abs(e.deltaY) <= Math.abs(e.deltaX)) return;
    e.preventDefault(); nav.scrollBy({ left: e.deltaY * 1.5, behavior: "auto" });
  }, { passive: false });
  addEventListener("resize", revisar);
  addEventListener("load", () => luego(verActiva));
  if (document.fonts) document.fonts.ready.then(() => luego(verActiva));
  // Los anchos cambian al cargar las fuentes y al esconder o mostrar pestañas (vista usuario/admin):
  // se vigila la barra y cada botón.
  const ro = new ResizeObserver(() => revisar());
  const vigilar = () => { ro.observe(nav); [...nav.children].forEach(b => ro.observe(b)); };
  vigilar();
  new MutationObserver(() => { vigilar(); luego(verActiva); }).observe(nav, { childList: true });
  new MutationObserver(() => luego(verActiva)).observe(document.documentElement, { attributes: true, attributeFilter: ["data-role"] });
  new MutationObserver(() => luego(verActiva)).observe(nav, { subtree: true, attributes: true, attributeFilter: ["aria-selected"] });
  luego(verActiva);
})();

(() => {
  const ids = ["catalogo-vivo", "graficas"];
  const secciones = ids.map(id => document.getElementById(id)).filter(Boolean);
  if (!secciones.length) return;
  const tema = () => (document.documentElement.dataset.theme === "dark" ? "oscuro" : "claro");
  const marco = s => s.querySelector("iframe");
  const decir = (f, msg) => { try { f.contentWindow && f.contentWindow.postMessage(Object.assign({ gestor: true }, msg), location.origin); } catch (e) { } };
  const conParams = url => url + (url.includes("?") ? "&" : "?") + "embebido=1&tema=" + tema();

  function revisar() {
    for (const s of secciones) {
      const f = marco(s), visible = s.classList.contains("active");
      if (visible && !f.getAttribute("src")) f.src = conParams(f.dataset.src.replace(/[?&]embebido=1/, ""));
      decir(f, { tipo: "visible", visible });
    }
  }
  secciones.forEach(s => new MutationObserver(revisar).observe(s, { attributes: true, attributeFilter: ["class"] }));
  new MutationObserver(() => secciones.forEach(s => decir(marco(s), { tipo: "tema", tema: tema() })))
    .observe(document.documentElement, { attributes: true, attributeFilter: ["data-theme"] });

  addEventListener("message", e => {
    if (e.origin !== location.origin || !e.data || !e.data.gestor || e.data.tipo !== "ir") return;
    const s = document.getElementById(e.data.pestana); if (!s || !ids.includes(e.data.pestana)) return;
    const url = String(e.data.url || "");
    if (!url.startsWith("/")) return;
    marco(s).src = conParams(url);
    if (typeof show === "function") show(e.data.pestana, true); else { const b = document.getElementById("tab-" + e.data.pestana); if (b) b.click(); }
  });
  revisar();
})();
