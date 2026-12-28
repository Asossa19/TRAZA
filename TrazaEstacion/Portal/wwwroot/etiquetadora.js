/* TRAZA Estación · Etiquetadora (desde el 28-12-2026 vive solo aquí): la pantalla es etiquetadora_ui.js (enlazado desde Traza\web\app
   hasta la fase 3). Plantillas, lista de tags, vista previa, impresión y últimas impresiones son de esta PC; de TRAZA solo vienen
   los datos de verificación y las rondas. */
async function vEtiquetadora(v) {
  const tid = new URLSearchParams(location.hash.split('?')[1] || '').get('tid');
  await window.EtiquetadoraUI.montar(v, {
    api: '/api/etiquetadora', tid, puedeImprimir: true,
    rondas: '/api/etiquetadora/rondas', rondaTags: (id, mag) => `/api/etiquetadora/rondas/${id}/${mag}`,
    avisar: (m, error) => toast(m, error),
    cls: { tarjeta: 'panel', sub: 'sub', primario: 'primario', aviso: 'aviso', avisoMal: 'aviso mal' },
  });
}
