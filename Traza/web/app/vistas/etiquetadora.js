// TRAZA · Etiquetadora: la pantalla es COMPARTIDA con la Estación (../etiquetadora_ui.js). Aquí solo se le dan las rutas de TRAZA.
// Fase 2 (16-12-2026): uno o varios tags (filtros o ronda), vista previa de cada etiqueta, historial con reimpresión.
import { avisar } from "../comun.js";

const V = 5;
const cargar = (global, archivo) => window[global] ? Promise.resolve() : new Promise((ok, mal) => {
  const s = document.createElement("script"); s.src = `/app/${archivo}?v=${V}`; s.onload = ok; s.onerror = () => mal(new Error("No se pudo cargar la Etiquetadora.")); document.head.append(s);
});

export default {
  async entrar(cont, params) {
    await Promise.all([cargar("EtiquetadoraUI", "etiquetadora_ui.js"), cargar("EtiquetadoraDisenador", "etiquetadora_disenador.js")]);
    const yo = await fetch("/api/portal", { credentials: "same-origin" }).then(r => r.json()).catch(() => ({}));
    await window.EtiquetadoraUI.montar(cont, {
      api: "/api/etiquetas", tid: params.get("tid"), puedeImprimir: !!(yo.tecnico || yo.admin),
      rondas: "/ct/api/rondas?cerradas=true", rondaTags: (id, mag) => `/${mag === "presion" ? "cp" : "ct"}/api/rondas/${id}`,
      avisar: (m, error) => avisar(m, error ? "error" : "ok"),
      cls: { tarjeta: "tarjeta", sub: "tenue", primario: "boton primario", aviso: "aviso", avisoMal: "aviso" },
    });
  },
};
