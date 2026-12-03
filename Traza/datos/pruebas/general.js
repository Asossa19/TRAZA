/* Prueba de punta a punta contra el servidor local (modo desarrollo). Resultado en <pre id="RESULT">.
   Con el panel del navegador oculto requestAnimationFrame no corre: se reemplaza por un temporizador. */
window.requestAnimationFrame = cb => setTimeout(() => cb(performance.now()), 16);
window.addEventListener('load', () => {
  const R = [], $ = s => document.querySelector(s), $$ = s => [...document.querySelectorAll(s)], wait = ms => new Promise(r => setTimeout(r, ms));
  window.addEventListener('error', e => R.push('ERROR JS: ' + e.message + ' @' + e.lineno));
  const api = (m, u, b) => fetch(u, { method: m, headers: b ? { 'Content-Type': 'application/json' } : {}, body: b ? JSON.stringify(b) : undefined }).then(r => r.status === 204 ? null : r.json());
  (async () => {
    try {
      await wait(3000);
      R.push('rol: ' + document.documentElement.dataset.role + ' · botón: ' + $('#roleBtn').textContent + ' · servidor local: ' + !!window.claude.local);
      $('#tab-disenador').click(); await wait(1500);
      R.push('7.1 estado: ' + $('#dz-status').innerText.replace(/\s+/g, ' '));
      R.push('catálogos: estados=' + $$('#dz-cats > div:first-child tbody tr').length + ' unidades=' + $$('#dz-cats > div:last-child tbody tr').length);
      R.push('propuesta: ' + $('#p3-prog').innerText.replace(/\s+/g, ' ').slice(0, 220));
      /* tiempo real: un cambio hecho "por otra persona" (fetch directo) debe aparecer solo */
      const v = await api('GET', '/api/doc?path=p3_valores&id=SISTEMA.TUR');
      await api('PUT', '/api/doc?path=p3_valores&id=SISTEMA.TUR', Object.assign({}, v.data, { desc: 'Turbina (prueba tiempo real)' }));
      $('#dz-tpls [data-fsel="SISTEMA"]').click(); await wait(1200);
      R.push('tiempo real: ' + ($$('#dz-vbody tr').map(t => t.innerText).find(t => t.includes('TUR')) || 'no').replace(/\s+/g, ' '));
      await api('PUT', '/api/doc?path=p3_valores&id=SISTEMA.TUR', v.data); await wait(800);
      R.push('restaurado: ' + ($$('#dz-vbody tr').map(t => t.innerText).find(t => t.includes('TUR')) || 'no').replace(/\s+/g, ' '));
      /* abrir una ficha y guardar un cambio */
      const ro = k => $$('#p3-rtree [data-ro]').find(x => x.dataset.ro.endsWith(k));
      const t1 = ro('|CHDJ'); if (t1) { t1.click(); await wait(300); const t2 = ro('|CHDJ/U1'); t2.click(); await wait(300); const t3 = ro('|CHDJ/U1/COJ'); t3.click(); await wait(600); }
      const row = $('#p3-rtree [data-rk]'); R.push('fila: ' + (row ? row.innerText.split('\n').slice(0, 2).join(' | ') : 'no hay'));
      if (row) {
        row.querySelector('.ds').click(); await wait(900);
        const tag = $('.drawer.open .dh h3, .drawer.open h3') ? $('.drawer.open h3').textContent : '?';
        $('#dc-inst').value = 'Prueba servidor local'; $('#dc-note').value = 'Prueba de guardado'; $('#dc-note').dispatchEvent(new Event('input', { bubbles: true })); await wait(200);
        $('#dc-save').click(); await wait(1500);
        R.push('guardar: ' + $('#dc-smsg').innerText + ' · tag=' + tag);
      }
      const esp = await api('GET', '/api/col?path=p3_CHDJ'); R.push('p3_CHDJ en servidor: ' + esp.docs.length + ' docs · seq=' + esp.seq);
      const ok = esp.docs.filter(d => d.data.inst === 'Prueba servidor local'); R.push('doc guardado con inst de prueba: ' + ok.map(d => d.id).join(','));
    } catch (e) { R.push('EXCEPCION: ' + e.message + ' ' + e.stack); }
    const pre = document.createElement('pre'); pre.id = 'RESULT'; pre.textContent = '###INI\n' + R.join('\n') + '\n###FIN'; document.body.appendChild(pre);
  })();
});
