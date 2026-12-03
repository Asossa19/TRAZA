/* Gestor de Tags · adaptador para el servidor interno.
   La página fue hecha para claude.ai y usa window.claude.use('db' | 'user' | 'downloads').
   Este archivo ofrece esa misma interfaz sobre el servidor local (/api/...), así la página no cambia.
   - db: colecciones y documentos (get, set, update, delete, onSnapshot) con avisos en tiempo real (EventSource).
   - user: la cuenta de Windows de quien abre la página.
   - downloads: no se ofrece; la página descarga sola con un enlace. */
(function () {
  'use strict';
  const md = Object.freeze({ fromCache: false, hasPendingWrites: false });
  const enc = encodeURIComponent;

  async function api(method, url, body) {
    let r;
    try {
      r = await fetch(url, { method, credentials: 'same-origin', cache: 'no-store',
        headers: body !== undefined ? { 'Content-Type': 'application/json' } : {}, body: body !== undefined ? JSON.stringify(body) : undefined });
    } catch (e) { throw { code: 'unavailable', message: 'Sin conexión con el servidor del Gestor de Tags.' }; }
    if (r.status === 204) return null;
    let j = null; try { j = await r.json(); } catch (e) { }
    if (!r.ok) throw { code: (j && j.code) || (r.status === 401 || r.status === 403 ? 'invalid_argument' : 'unavailable'), message: (j && j.message) || r.statusText };
    return j;
  }
  const clone = d => d == null ? d : JSON.parse(JSON.stringify(d));
  const snapDoc = (id, data, exists) => ({ id, exists: exists !== false && data !== undefined, data: () => clone(data), metadata: md });

  /* ---- Avisos en tiempo real: una sola conexión para toda la página ---- */
  const subs = new Set();
  let es = null, opened = false;
  function stream() {
    if (es) return;
    es = new EventSource('/api/eventos', { withCredentials: true });
    es.onmessage = ev => { let e; try { e = JSON.parse(ev.data); } catch (x) { return; } subs.forEach(s => { try { s.onEvent(e); } catch (x) { console.error(x); } }); };
    /* El navegador reconecta solo; al volver se releen las colecciones abiertas para no perder cambios */
    es.onopen = () => { if (opened) subs.forEach(s => s.resync()); opened = true; };
  }

  /* ---- Suscripción a una colección ---- */
  function colSub(path, cb, errCb) {
    const s = { cache: new Map(), seq: -1, buf: [], live: true, loading: false };
    const emit = ch => {
      if (!s.live) return;
      const docs = [...s.cache].map(([id, d]) => snapDoc(id, d));
      try { cb({ docChanges: () => ch, docs, size: docs.length, empty: !docs.length, metadata: md, forEach: f => docs.forEach(f) }); } catch (x) { console.error(x); }
    };
    const apply = evs => {
      const ch = [];
      evs.forEach(e => {
        if (e.col !== path || e.seq <= s.seq) return;
        const had = s.cache.has(e.id);
        if (e.type === 'removed') { if (had) { const old = s.cache.get(e.id); s.cache.delete(e.id); ch.push({ type: 'removed', doc: snapDoc(e.id, old) }); } }
        else { s.cache.set(e.id, e.data); ch.push({ type: had ? 'modified' : 'added', doc: snapDoc(e.id, e.data) }); }
        s.seq = Math.max(s.seq, e.seq);
      });
      if (ch.length) emit(ch);
    };
    s.onEvent = e => { if (e.col !== path) return; if (s.loading) s.buf.push(e); else apply([e]); };
    const load = async first => {
      s.loading = true; s.buf = [];
      try {
        const r = await api('GET', '/api/col?path=' + enc(path));
        const now = new Map(r.docs.map(d => [d.id, d.data])), ch = [];
        if (first) now.forEach((d, id) => ch.push({ type: 'added', doc: snapDoc(id, d) }));
        else {
          s.cache.forEach((d, id) => { if (!now.has(id)) ch.push({ type: 'removed', doc: snapDoc(id, d) }); });
          now.forEach((d, id) => { if (!s.cache.has(id)) ch.push({ type: 'added', doc: snapDoc(id, d) }); else if (JSON.stringify(s.cache.get(id)) !== JSON.stringify(d)) ch.push({ type: 'modified', doc: snapDoc(id, d) }); });
        }
        s.cache = now; s.seq = r.seq; s.loading = false;
        if (first || ch.length) emit(ch);   // la primera lectura siempre avisa, aunque esté vacía (la página la usa como "listo")
        const b = s.buf; s.buf = []; apply(b);
      } catch (e) { s.loading = false; if (s.live && errCb) errCb(e); }
    };
    s.resync = () => load(false);
    subs.add(s); stream(); load(true);
    return () => { s.live = false; subs.delete(s); };
  }

  /* ---- Suscripción a un documento ---- */
  function docSub(path, id, cb, errCb) {
    const s = { seq: -1, buf: [], live: true, loading: false, data: undefined };
    const emit = () => { if (s.live) try { cb(snapDoc(id, s.data, s.data !== undefined)); } catch (x) { console.error(x); } };
    const apply = evs => { let ch = false; evs.forEach(e => { if (e.col !== path || e.id !== id || e.seq <= s.seq) return; s.data = e.type === 'removed' ? undefined : e.data; s.seq = e.seq; ch = true; }); if (ch) emit(); };
    s.onEvent = e => { if (e.col !== path || e.id !== id) return; if (s.loading) s.buf.push(e); else apply([e]); };
    const load = async () => {
      s.loading = true; s.buf = [];
      try { const r = await api('GET', '/api/doc?path=' + enc(path) + '&id=' + enc(id)); s.data = r.exists ? r.data : undefined; s.seq = r.seq; s.loading = false; emit(); const b = s.buf; s.buf = []; apply(b); }
      catch (e) { s.loading = false; if (s.live && errCb) errCb(e); }
    };
    s.resync = load;
    subs.add(s); stream(); load();
    return () => { s.live = false; subs.delete(s); };
  }

  let autoN = 0;
  const autoId = () => Date.now().toString(36) + Math.random().toString(36).slice(2, 10) + (++autoN).toString(36);
  function docRef(path, id) {
    const q = '/api/doc?path=' + enc(path) + '&id=' + enc(id);
    return {
      id, path: path + '/' + id,
      get: async () => { const r = await api('GET', q); return snapDoc(id, r.exists ? r.data : undefined, r.exists); },
      set: async data => { await api('PUT', q, data); },
      update: async data => { await api('PATCH', q, data); },
      delete: async () => { await api('DELETE', q); },
      onSnapshot: (cb, errCb) => docSub(path, id, cb, errCb),
      collection: sub => colRef(path + '/' + id + '/' + sub)
    };
  }
  function colRef(path) {
    return {
      id: path.split('/').pop(), path,
      doc: id => docRef(path, id || autoId()),
      add: async data => { const r = docRef(path, autoId()); await r.set(data); return r; },
      get: async () => { const r = await api('GET', '/api/col?path=' + enc(path)); const docs = r.docs.map(d => snapDoc(d.id, d.data)); return { docs, size: docs.length, empty: !docs.length, metadata: md, forEach: f => docs.forEach(f) }; },
      onSnapshot: (cb, errCb) => colSub(path, cb, errCb)
    };
  }
  const DB = { collection: colRef, doc: p => { const a = p.split('/'); const id = a.pop(); return docRef(a.join('/'), id); } };

  /* ---- Usuario ---- */
  let meP = null;
  const me = () => (meP = meP || api('GET', '/api/yo').catch(e => { meP = null; throw e; }));
  const USER = {
    me: async () => clone(await me()),
    id: async () => (await me()).id,
    can: async () => !!(await me()).canEdit,
    profiles: async ids => (ids && ids.length ? (await api('POST', '/api/perfiles', { ids })) || {} : {})
  };

  window.claude = Object.assign(window.claude || {}, {
    use: async name => name === 'db' ? DB : name === 'user' ? USER : null,
    local: true
  });
})();
