/* FaceAttend - shared UI helpers */
(function () {
  const $ = (s, r = document) => r.querySelector(s);
  const FA = (window.FA = window.FA || {});

  FA.csrf = () => document.querySelector('meta[name="csrf"]')?.content || '';

  /** fetch wrapper: CSRF header, JSON in/out, readable errors (incl. network failures). */
  FA.api = async function (url, { method = 'GET', body = null } = {}) {
    let res;
    try {
      res = await fetch(url, {
        method,
        headers: { 'Accept': 'application/json', ...(body ? { 'Content-Type': 'application/json' } : {}), 'RequestVerificationToken': FA.csrf() },
        body: body ? JSON.stringify(body) : null,
        credentials: 'same-origin'
      });
    } catch (e) {
      const err = new Error('Cannot reach the server. Check your connection and try again.'); err.kind = 'network'; throw err;
    }
    if (res.status === 401) { location.href = '/Account/Login?returnUrl=' + encodeURIComponent(location.pathname); throw new Error('Session expired. Please sign in again.'); }
    let data = null;
    const text = await res.text();
    try { data = text ? JSON.parse(text) : null; } catch { /* not json */ }
    if (!res.ok) {
      const err = new Error((data && (data.error || data.title)) || `Request failed (${res.status}).`);
      err.status = res.status; err.kind = data?.kind; throw err;
    }
    return data;
  };

  FA.toast = function (message, type = 'success') {
    const c = $('#toasts'); if (!c) return alert(message);
    const el = document.createElement('div');
    el.className = `toast align-items-center text-bg-${type} border-0`;
    el.innerHTML = `<div class="d-flex"><div class="toast-body"></div><button class="btn-close btn-close-white me-2 m-auto" data-bs-dismiss="toast"></button></div>`;
    el.querySelector('.toast-body').textContent = message;
    c.appendChild(el);
    const t = new bootstrap.Toast(el, { delay: 4500 }); t.show();
    el.addEventListener('hidden.bs.toast', () => el.remove());
  };

  FA.initials = (n) => (n || '?').split(/\s+/).filter(Boolean).map((p, i, a) => (i === 0 || i === a.length - 1) ? p[0] : '').join('').toUpperCase();
  FA.esc = (s) => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

  // theme
  const themeBtn = $('#themeBtn');
  const syncIcon = () => { if (themeBtn) themeBtn.innerHTML = document.documentElement.getAttribute('data-bs-theme') === 'dark' ? '<i class="bi bi-sun"></i>' : '<i class="bi bi-moon-stars"></i>'; };
  syncIcon();
  themeBtn?.addEventListener('click', () => {
    const next = document.documentElement.getAttribute('data-bs-theme') === 'dark' ? 'light' : 'dark';
    document.documentElement.setAttribute('data-bs-theme', next);
    try { localStorage.setItem('fa-theme', next); } catch { }
    syncIcon(); document.dispatchEvent(new CustomEvent('fa:theme'));
  });

  // mobile menu
  $('#menuBtn')?.addEventListener('click', () => document.body.classList.toggle('menu-open'));
  $('#sidebarBackdrop')?.addEventListener('click', () => document.body.classList.remove('menu-open'));

  // confirm dialogs: <form data-confirm="Delete this?">
  document.addEventListener('submit', (e) => {
    const msg = e.target?.dataset?.confirm;
    if (msg && !confirm(msg)) e.preventDefault();
  });

  // quick client-side table filter: <input data-filter="#tableId">
  document.querySelectorAll('[data-filter]').forEach(inp => {
    inp.addEventListener('input', () => {
      const q = inp.value.trim().toLowerCase();
      document.querySelectorAll(inp.dataset.filter + ' tbody tr').forEach(tr => { tr.hidden = q && !tr.textContent.toLowerCase().includes(q); });
    });
  });

  // auto-dismiss flash
  setTimeout(() => document.querySelectorAll('.flash.alert-success').forEach(a => bootstrap.Alert.getOrCreateInstance(a).close()), 6000);

  // service health badge (DB + Blob storage)
  const health = $('#health');
  if (health) {
    fetch('/health', { cache: 'no-store' }).then(async r => {
      const j = await r.json().catch(() => ({}));
      const ok = r.ok;
      health.classList.add(ok ? 'ok' : 'bad');
      health.querySelector('.txt').textContent = ok ? 'Database & storage online' :
        `DB: ${j.database ?? '?'} · Storage: ${j.blobStorage ?? '?'}`;
    }).catch(() => { health.classList.add('bad'); health.querySelector('.txt').textContent = 'Server unreachable'; });
  }
})();
