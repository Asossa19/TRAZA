/* TRAZA Estación · Etiquetadora: la pantalla es COMPARTIDA con TRAZA (etiquetadora_ui.js, enlazado desde Traza\web\app).
   Aquí solo se le dan las rutas de la Estación: plantillas y datos vienen de TRAZA, la vista previa y la impresión son locales. */
async function vEtiquetadora(v) {
  const tid = new URLSearchParams(location.hash.split('?')[1] || '').get('tid');
  await window.EtiquetadoraUI.montar(v, {
    api: '/api/etiquetadora', tid, puedeImprimir: true,
    rondas: '/api/etiquetadora/rondas', rondaTags: (id, mag) => `/api/etiquetadora/rondas/${id}/${mag}`,
    avisar: (m, error) => toast(m, error),
    cls: { tarjeta: 'panel', sub: 'sub', primario: 'primario', aviso: 'aviso', avisoMal: 'aviso mal' },
  });
}
