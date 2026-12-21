// TRAZA · Etiquetadora: la pantalla es COMPARTIDA con la Estación (../etiquetadora_ui.js). Aquí solo se le dan las rutas de TRAZA.
// Diseñador e historial. Desde el 21-12-2026 se imprime SOLO en la Estación: TRAZA pasa a un servidor y la Brady va por USB.
import { avisar } from "../comun.js";

const V = 6;
const cargar = (global, archivo) => window[global] ? Promise.resolve() : new Promise((ok, mal) => {
  const s = document.createElement("script"); s.src = `/app/${archivo}?v=${V}`; s.onload = ok; s.onerror = () => mal(new Error("No se pudo cargar la Etiquetadora.")); document.head.append(s);
});

export default {
  async entrar(cont) {
    await Promise.all([cargar("EtiquetadoraUI", "etiquetadora_ui.js"), cargar("EtiquetadoraDisenador", "etiquetadora_disenador.js")]);
    await window.EtiquetadoraUI.montar(cont, {
      api: "/api/etiquetas", puedeImprimir: false,
      avisar: (m, error) => avisar(m, error ? "error" : "ok"),
      cls: { tarjeta: "tarjeta", sub: "tenue", primario: "boton primario", aviso: "aviso", avisoMal: "aviso" },
    });
  },
};
