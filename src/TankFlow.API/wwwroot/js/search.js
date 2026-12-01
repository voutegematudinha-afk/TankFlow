/**
 * TankFlow — Busca global
 * Procura OPs, clientes, TAGs de equipamento e procedimentos em um só lugar.
 *
 * Somente frontend: reutiliza endpoints existentes
 *   GET /api/production-orders
 *   GET /api/custom-records/{completed-hidden | procedure | equipment-archive |
 *                            calibration-equipment | machine-maintenance | equipment-calibration}
 * Atalhos: Ctrl+K (ou Cmd+K) e "/" fora de campos de texto.
 */
(function (global) {
  'use strict';

  const CACHE_MS = 60000;
  const MIN_CHARS = 2;
  const MAX_PER_GROUP = 8;

  const ASSET_SOURCES = [
    { type: 'calibration-equipment', label: 'Calibração de solda', view: 'calibration' },
    { type: 'machine-maintenance', label: 'Manutenção de máquinas', view: 'maintenance' },
    { type: 'equipment-calibration', label: 'Calibração de equipamentos', view: 'equipment-calibration' },
  ];

  const GROUPS = [
    { kind: 'op', label: 'Ordens de Produção' },
    { kind: 'client', label: 'Clientes' },
    { kind: 'tag', label: 'TAGs de equipamento' },
    { kind: 'proc', label: 'Procedimentos' },
  ];

  let cache = null; // { at, user, entries, failed }
  let loading = null;
  let current = []; // resultados exibidos (ordem visual)
  let activeIdx = -1;
  let overlay = null;

  // ---------- utilidades ----------
  function esc(v) {
    if (typeof global.escapeAssetText === 'function') return global.escapeAssetText(v);
    return String(v ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  }

  function norm(v) {
    return String(v ?? '').normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase().trim();
  }

  function pick(o, ...keys) {
    for (const k of keys) {
      const val = o && o[k];
      if (val !== undefined && val !== null && String(val) !== '') return String(val);
    }
    return '';
  }

  function sleep(ms) { return new Promise((r) => setTimeout(r, ms)); }

  async function waitFor(fn, timeout = 5000, step = 100) {
    const end = Date.now() + timeout;
    while (Date.now() < end) {
      try { const v = fn(); if (v) return v; } catch (_) { /* ignore */ }
      await sleep(step);
    }
    return null;
  }

  function currentUser() {
    try { return (typeof global.getSession === 'function' && (global.getSession() || {}).user) || ''; } catch (_) { return ''; }
  }

  function localTodayKey() {
    const d = new Date();
    return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
  }

  function daysUntil(dateKey) {
    if (!/^\d{4}-\d{2}-\d{2}$/.test(dateKey || '')) return null;
    return Math.round((Date.parse(dateKey + 'T00:00:00Z') - Date.parse(localTodayKey() + 'T00:00:00Z')) / 86400000);
  }

  // ---------- índice ----------
  function makeEntry(base, fields) {
    base.fieldsN = fields.map(norm); // o primeiro campo é o principal
    return base;
  }

  function buildEntries(raw) {
    const entries = [];
    const hiddenIds = new Set((raw.hidden || []).map((r) => String(pick(r, 'parentId', 'ParentId'))));
    const orders = (raw.orders || []).filter((o) => !(o.status === 'Completed' && hiddenIds.has(String(o.id))));

    const clients = new Map();
    for (const o of orders) {
      const customer = pick(o, 'customerName');
      entries.push(makeEntry({
        kind: 'op', id: o.id,
        title: pick(o, 'orderNumber') || '(sem número)',
        sub: `${customer || 'Cliente —'} · ${pick(o, 'productDescription', 'productCode')}`,
        work: pick(o, 'projectWork'),
        completed: o.status === 'Completed',
      }, [pick(o, 'orderNumber'), customer, pick(o, 'productCode'), pick(o, 'productDescription'), pick(o, 'purchaseOrder'), pick(o, 'projectWork')]));
      if (customer) {
        const key = norm(customer);
        const c = clients.get(key) || { name: customer, count: 0 };
        c.count += 1;
        clients.set(key, c);
      }
    }
    for (const c of clients.values()) {
      entries.push(makeEntry({
        kind: 'client', name: c.name, title: c.name,
        sub: `${c.count} OP${c.count === 1 ? '' : 's'} · filtrar lista de OPs`,
      }, [c.name]));
    }

    const archived = new Set((raw.archive || []).map((a) => `${pick(a, 'originalType')}:${pick(a, 'originalId', 'parentId')}`));
    for (const src of ASSET_SOURCES) {
      for (const r of (raw.assets && raw.assets[src.type]) || []) {
        const id = pick(r, 'id', 'Id');
        if (!id || archived.has(`${src.type}:${id}`)) continue;
        const tag = pick(r, 'tag', 'Tag');
        const categoryName = pick(r, 'categoryName');
        entries.push(makeEntry({
          kind: 'tag', id, type: src.type, view: src.view, srcLabel: src.label,
          categoryId: pick(r, 'categoryId'), categoryName, tag: tag || 'Sem TAG',
          title: tag || 'Sem TAG',
          sub: src.label + (categoryName ? ' · ' + categoryName : ''),
          days: daysUntil(pick(r, 'validityDate').slice(0, 10)),
        }, [tag, categoryName, src.label]));
      }
    }

    for (const p of raw.procedures || []) {
      const id = pick(p, 'id', 'Id');
      if (!id) continue;
      const code = pick(p, 'code', 'Code'), title = pick(p, 'title', 'Title');
      const category = pick(p, 'category', 'Category'), revision = pick(p, 'revision', 'Revision');
      const status = pick(p, 'status', 'Status') || 'Vigente';
      entries.push(makeEntry({
        kind: 'proc', id, code, procTitle: title,
        title: (code ? code + ' — ' : '') + (title || 'Sem título'),
        sub: `${category || 'Geral'} · Rev. ${revision || '—'} · ${status}`,
      }, [code, title, category, revision]));
    }
    return entries;
  }

  async function loadData(force) {
    const user = currentUser();
    if (!force && cache && cache.user === user && Date.now() - cache.at < CACHE_MS) return cache;
    if (loading) return loading;
    loading = (async () => {
      const failed = new Set();
      const get = (label, path) => global.api(path)
        .then((r) => (Array.isArray(r) ? r : []))
        .catch(() => { failed.add(label); return []; });
      const [orders, hidden, procedures, archive, ...assetLists] = await Promise.all([
        get('OPs', '/api/production-orders'),
        get('OPs', '/api/custom-records/completed-hidden'),
        get('Procedimentos', '/api/custom-records/procedure'),
        get('TAGs', '/api/custom-records/equipment-archive'),
        ...ASSET_SOURCES.map((s) => get('TAGs', '/api/custom-records/' + s.type)),
      ]);
      const assets = {};
      ASSET_SOURCES.forEach((s, i) => { assets[s.type] = assetLists[i]; });
      cache = { at: Date.now(), user, entries: buildEntries({ orders, hidden, procedures, archive, assets }), failed: [...failed] };
      return cache;
    })();
    try { return await loading; } finally { loading = null; }
  }

  // ---------- busca ----------
  function escRe(s) { return s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'); }

  function scoreEntry(e, terms) {
    let total = 0;
    for (const t of terms) {
      let best = Infinity;
      e.fieldsN.forEach((f, i) => {
        if (!f) return;
        let s;
        if (f === t.v) s = 0;
        else if (f.startsWith(t.v)) s = 1;
        else if (t.wordRe.test(f)) s = 2;
        else if (f.includes(t.v)) s = 3;
        else return;
        if (i === 0) s -= 0.5; // campo principal pesa mais
        if (s < best) best = s;
      });
      if (best === Infinity) return null; // todos os termos precisam casar
      total += best;
    }
    return total;
  }

  const titleOrder = new Intl.Collator('pt-BR', { numeric: true });

  function search(entries, query) {
    const terms = norm(query).split(/\s+/).filter(Boolean).map((v) => ({ v, wordRe: new RegExp('(^|[\\s\\-_/.])' + escRe(v)) }));
    const out = {};
    for (const g of GROUPS) out[g.kind] = { total: 0, items: [] };
    if (!terms.length || norm(query).length < MIN_CHARS) return out;
    const scored = [];
    for (const e of entries) {
      const s = scoreEntry(e, terms);
      if (s !== null) scored.push({ e, s });
    }
    scored.sort((a, b) => a.s - b.s || titleOrder.compare(a.e.title, b.e.title));
    for (const { e } of scored) {
      const g = out[e.kind];
      g.total += 1;
      if (g.items.length < MAX_PER_GROUP) g.items.push(e);
    }
    return out;
  }

  // ---------- interface ----------
  function badgesFor(e) {
    const b = [];
    if (e.kind === 'op') {
      if (e.work) b.push(`<span class="project-work-badge ${e.work === 'PRL' ? 'prl' : 'prt'}">${esc(e.work)}</span>`);
      if (e.completed) b.push('<span class="tf-search-badge">Concluída</span>');
    } else if (e.kind === 'tag' && e.days !== null && e.days <= 7) {
      const txt = e.days < 0 ? 'Vencida' : e.days === 0 ? 'Vence hoje' : `Vence em ${e.days} d`;
      b.push(`<span class="tf-search-badge ${e.days < 0 ? 'danger' : 'warning'}">${txt}</span>`);
    }
    return b.join('');
  }

  function setActive(idx, scroll) {
    const items = overlay ? overlay.querySelectorAll('.tf-search-item') : [];
    if (!items.length) { activeIdx = -1; return; }
    activeIdx = Math.max(0, Math.min(items.length - 1, idx));
    items.forEach((el, i) => el.classList.toggle('active', i === activeIdx));
    if (scroll) items[activeIdx].scrollIntoView({ block: 'nearest' });
  }

  function render() {
    if (!overlay) return;
    const input = overlay.querySelector('#tfSearchInput');
    const status = overlay.querySelector('#tfSearchStatus');
    const host = overlay.querySelector('#tfSearchResults');
    const q = input.value;
    current = [];
    activeIdx = -1;

    if (!cache) { status.textContent = 'Carregando dados…'; host.innerHTML = ''; return; }
    const failedMsg = cache.failed.length ? ` Não foi possível carregar: ${cache.failed.join(', ')}.` : '';
    if (norm(q).length < MIN_CHARS) {
      status.textContent = `Digite ao menos ${MIN_CHARS} caracteres: número da OP, cliente, TAG ou código do procedimento.${failedMsg}`;
      host.innerHTML = '';
      return;
    }
    const res = search(cache.entries, q);
    let html = '', total = 0;
    for (const g of GROUPS) {
      const r = res[g.kind];
      if (!r.total) continue;
      total += r.total;
      html += `<div class="tf-search-group">${g.label} <span>${r.total}</span></div>`;
      for (const e of r.items) {
        html += `<button type="button" class="tf-search-item" role="option" data-i="${current.length}"><span class="tf-search-main"><strong>${esc(e.title)}</strong><small>${esc(e.sub)}</small></span><span class="tf-search-badges">${badgesFor(e)}</span></button>`;
        current.push(e);
      }
      if (r.total > r.items.length) html += `<div class="tf-search-more">+ ${r.total - r.items.length} resultado(s) — refine a busca</div>`;
    }
    host.innerHTML = html;
    status.textContent = total ? `${total} resultado(s). ↑ ↓ para navegar, Enter para abrir, Esc para fechar.${failedMsg}` : `Nada encontrado para “${q.trim()}”.${failedMsg}`;
    setActive(0, false);
  }

  function ensureOverlay() {
    if (overlay) return overlay;
    overlay = document.createElement('div');
    overlay.id = 'tfSearchOverlay';
    overlay.className = 'modal tf-search-overlay hidden';
    overlay.setAttribute('role', 'dialog');
    overlay.setAttribute('aria-modal', 'true');
    overlay.setAttribute('aria-label', 'Busca global');
    overlay.innerHTML = `<div class="modal-content tf-search-box">
      <div class="tf-search-head">
        <input id="tfSearchInput" type="search" autocomplete="off" spellcheck="false" placeholder="Buscar OP, cliente, TAG de equipamento ou procedimento..." aria-label="Buscar" />
        <button class="btn sm" type="button" id="tfSearchClose" aria-label="Fechar busca">Esc</button>
      </div>
      <div id="tfSearchStatus" class="tf-search-status"></div>
      <div id="tfSearchResults" class="tf-search-results" role="listbox"></div>
    </div>`;
    document.body.appendChild(overlay);

    const input = overlay.querySelector('#tfSearchInput');
    input.addEventListener('input', render);
    overlay.addEventListener('mousedown', (ev) => { if (ev.target === overlay) closeGlobalSearch(); });
    overlay.querySelector('#tfSearchClose').addEventListener('click', closeGlobalSearch);
    overlay.querySelector('#tfSearchResults').addEventListener('click', (ev) => {
      const btn = ev.target.closest('.tf-search-item');
      if (btn) openEntry(current[Number(btn.dataset.i)]);
    });
    overlay.addEventListener('keydown', (ev) => {
      if (ev.key === 'Escape') { ev.preventDefault(); closeGlobalSearch(); }
      else if (ev.key === 'ArrowDown') { ev.preventDefault(); setActive(activeIdx + 1, true); }
      else if (ev.key === 'ArrowUp') { ev.preventDefault(); setActive(activeIdx - 1, true); }
      else if (ev.key === 'Enter' && current[activeIdx]) { ev.preventDefault(); openEntry(current[activeIdx]); }
    });
    return overlay;
  }

  function openGlobalSearch() {
    ensureOverlay();
    overlay.classList.remove('hidden');
    const input = overlay.querySelector('#tfSearchInput');
    input.focus();
    input.select();
    render();
    loadData(false).then(render).catch(() => {
      const st = overlay.querySelector('#tfSearchStatus');
      if (st) st.textContent = 'Falha ao carregar dados para a busca. Tente novamente.';
    });
  }

  function closeGlobalSearch() {
    if (overlay) overlay.classList.add('hidden');
  }

  // ---------- navegação ao abrir um resultado ----------
  function goView(view) {
    const btn = document.querySelector('.nav-btn[data-view="' + view + '"]');
    if (btn) btn.click();
    return !!btn;
  }

  function setValue(id, value) {
    const el = document.getElementById(id);
    if (el) el.value = value;
  }

  // Espera o elemento existir e ficar estável (a lista pode ser redesenhada logo após carregar).
  async function findStable(id) {
    let el = await waitFor(() => document.getElementById(id));
    if (!el) return null;
    await sleep(350);
    return document.getElementById(id) || el;
  }

  function reveal(el) {
    if (!el) return;
    if (el.tagName === 'DETAILS') el.open = true;
    el.scrollIntoView({ behavior: 'smooth', block: 'center' });
    el.classList.add('tf-search-flash');
    setTimeout(() => el.classList.remove('tf-search-flash'), 2500);
  }

  async function openTag(e) {
    const fallback = () => (typeof global.toast === 'function') &&
      global.toast(`TAG ${e.tag}: aba "${e.srcLabel}"${e.categoryName ? ', categoria ' + e.categoryName : ''}.`, true);
    if (!goView(e.view)) return;
    if (e.type === 'calibration-equipment') {
      const el = await findStable('weld-record-' + e.id);
      if (el) reveal(el); else fallback();
      return;
    }
    // Manutenção / Calibração de equipamentos: os itens ficam dentro de categorias.
    const listId = e.type === 'machine-maintenance' ? 'machineMaintenanceList' : 'equipmentCalibrationList';
    const ready = await waitFor(() => {
      const host = document.getElementById(listId);
      return host && host.children.length && !/Carregando/.test(host.textContent);
    });
    if (!ready || !e.categoryId || typeof global.openAssetCategory !== 'function') { fallback(); return; }
    global.openAssetCategory(e.type, e.categoryId, e.categoryName);
    const el = await findStable('asset-record-' + e.id);
    if (el) reveal(el); else fallback();
  }

  async function openEntry(e) {
    if (!e) return;
    closeGlobalSearch();
    if (e.kind === 'op') {
      if (!goView('orders')) return;
      if (typeof global.showOrder === 'function') global.showOrder(e.id);
      setTimeout(() => document.getElementById('orderDetail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }), 600);
    } else if (e.kind === 'client') {
      if (!goView('orders')) return;
      setValue('ordersSearch', e.name);
      setValue('ordersWorkFilter', '');
      setValue('ordersStatusFilter', '');
      if (typeof global.filterOrdersTable === 'function') global.filterOrdersTable();
      if (typeof global.toast === 'function') global.toast(`OPs em andamento filtradas por cliente: ${e.name}`, true);
    } else if (e.kind === 'proc') {
      if (!goView('procedures')) return;
      setValue('proceduresSearch', e.code || e.procTitle);
      setValue('proceduresCategoryFilter', '');
      setValue('proceduresStatusFilter', '');
      if (typeof global.filterProceduresList === 'function') global.filterProceduresList();
      const el = await findStable('procedure-' + e.id);
      if (el) reveal(el);
    } else if (e.kind === 'tag') {
      await openTag(e);
    }
  }

  // ---------- atalhos ----------
  function isTyping(t) {
    return !!t && (['INPUT', 'TEXTAREA', 'SELECT'].includes(t.tagName) || t.isContentEditable);
  }

  document.addEventListener('keydown', (ev) => {
    const isK = (ev.ctrlKey || ev.metaKey) && !ev.altKey && !ev.shiftKey && String(ev.key).toLowerCase() === 'k';
    const isSlash = ev.key === '/' && !ev.ctrlKey && !ev.metaKey && !ev.altKey && !isTyping(ev.target);
    if (!isK && !isSlash) return;
    const gate = document.getElementById('loginGate');
    if (gate && !gate.classList.contains('hidden')) return; // sem sessão
    ev.preventDefault();
    openGlobalSearch();
  });

  global.openGlobalSearch = openGlobalSearch;
  global.closeGlobalSearch = closeGlobalSearch;
  global.TankFlowSearch = { _buildEntries: buildEntries, _search: search, _norm: norm };
})(window);
