// Gestor de Tags · conecta las pestañas "Catálogo vivo" y "Gráficas" con la página del reporte.
// - Carga cada pestaña la primera vez que se abre.
// - Les pasa el tema (claro u oscuro) del reporte y sus cambios.
// - Les avisa cuándo están visibles (las Gráficas pausan el tiempo real al cambiar de pestaña).
// - Atiende los saltos entre pestañas (p. ej. «Graficar» desde una ficha del catálogo).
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
