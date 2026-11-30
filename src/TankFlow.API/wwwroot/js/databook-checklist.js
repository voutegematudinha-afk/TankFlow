/**
 * TankFlow — Checklist visual de Data Book por OP
 *
 * Regra única de contagem (a mesma do ZIP e da tela "Documentos Data Book"):
 * uma pasta está OK quando tem pelo menos 1 arquivo anexado direto nela
 * OU vinculado automaticamente (certificados dos materiais, EPS/RQPS/CQS dos
 * soldadores e anexos dos relatórios de LP).
 *
 * Reutiliza apenas o que já existe: getOrderDataBookModel, dataBookDocCategories
 * (app.main.js) e os endpoints GET /api/attachments/... e /api/custom-records/...
 */
(function (global) {
  'use strict';

  function esc(v) {
    if (typeof global.escapeAssetText === 'function') return global.escapeAssetText(v);
    return String(v ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  }

  function sleep(ms) { return new Promise((r) => setTimeout(r, ms)); }

  async function waitFor(fn, timeout = 8000, step = 150) {
    const end = Date.now() + timeout;
    while (Date.now() < end) {
      try { const v = fn(); if (v) return v; } catch (_) { /* ignore */ }
      await sleep(step);
    }
    return null;
  }

  const list = (path) => global.api(path).then((r) => (Array.isArray(r) ? r : [])).catch(() => []);
  const enc = encodeURIComponent;

  // ---------- contagem ----------
  async function countManual(orderId, key) {
    return (await list(`/api/attachments/databook-docs/${orderId}?category=${enc(key)}`)).length;
  }

  // Mesmos vínculos automáticos de renderLinkedDataBookFiles (app.main.js).
  async function countLinked(orderId, key) {
    let total = 0;
    if (key === 'certificados-materiais') {
      const materials = await list('/api/custom-records/order-material?parentId=' + enc(orderId));
      const lists = await Promise.all(materials.map((m) => list(`/api/attachments/material/${enc(m.id)}?category=certificado`)));
      lists.forEach((l) => { total += l.length; });
    } else if (key === 'eps-rqs-cqs-soldador') {
      const welders = await list('/api/custom-records/order-welder?parentId=' + enc(orderId));
      const lists = await Promise.all(welders.map((w) => list(`/api/attachments/order-welder/${enc(w.id)}`)));
      lists.forEach((l) => { total += l.filter((f) => ['EPS', 'RQPS', 'CQS'].includes(String(f.category).toUpperCase())).length; });
    } else if (key === 'relatorio-lp') {
      const reports = (await list('/api/lp-reports')).filter((r) => r.parentId === orderId);
      const lists = await Promise.all(reports.map((r) => list(`/api/attachments/lp-report/${enc(r.id)}`)));
      lists.forEach((l) => { total += l.length; });
    }
    return total;
  }

  /** Checklist completo de uma OP: uma linha por pasta do modelo da OP. */
  async function getDataBookChecklist(orderId) {
    const cats = typeof dataBookDocCategories !== 'undefined' ? dataBookDocCategories : [];
    const model = await getOrderDataBookModel(orderId);
    const keys = new Set(model.keys || cats.map((c) => c.key));
    const selected = cats.filter((c) => keys.has(c.key));
    const rows = await Promise.all(selected.map(async (c) => {
      const [manual, linked] = await Promise.all([countManual(orderId, c.key), countLinked(orderId, c.key)]);
      return { key: c.key, label: c.label, manual, linked, count: manual + linked, ok: manual + linked > 0 };
    }));
    return summarize(orderId, model.name || 'padrao', rows);
  }

  function summarize(orderId, modelName, rows) {
    const filled = rows.filter((r) => r.ok).length;
    const total = rows.length;
    return {
      orderId, modelName, rows, filled, total,
      pct: total ? Math.round((filled * 100) / total) : 0,
      missing: rows.filter((r) => !r.ok).map((r) => r.label),
    };
  }

  /** Resumo no formato usado por Pendências/Rastreabilidade/Data Books. */
  async function getDataBookStats(orderId) {
    const d = await getDataBookChecklist(orderId);
    if (!d.total) return { pct: 100, filled: 0, total: 0, missing: [] };
    return { pct: d.pct, filled: d.filled, total: d.total, missing: d.missing };
  }

  // ---------- visual ----------
  function checklistHtml(d) {
    if (!d.total) return '<small class="muted">Nenhuma pasta neste modelo de Data Book.</small>';
    const tone = d.pct >= 100 ? 'ok' : d.pct === 0 ? 'bad' : 'warn';
    const tiles = d.rows.map((r) => {
      const detail = r.ok
        ? `${r.count} arquivo${r.count === 1 ? '' : 's'}${r.linked && !r.manual ? ' · automático' : ''}`
        : 'Falta';
      return `<button type="button" class="db-check-tile ${r.ok ? 'ok' : 'missing'}" data-key="${esc(r.key)}" title="${esc(r.label)} — clique para abrir a pasta">`
        + `<span class="db-check-icon" aria-hidden="true">${r.ok ? '✔' : '✖'}</span>`
        + `<span class="db-check-label">${esc(r.label)}</span><small>${detail}</small></button>`;
    }).join('');
    return `<div class="db-check-head"><strong>${d.filled}/${d.total} pastas com arquivo (${d.pct}%)</strong>`
      + `<span class="muted">Modelo: ${esc(d.modelName === 'padrao' ? 'Padrão' : d.modelName)}</span></div>`
      + `<div class="db-check-bar"><span class="${tone}" style="width:${d.pct}%"></span></div>`
      + `<div class="db-check-grid">${tiles}</div>`;
  }

  function paint(host, d) {
    host.innerHTML = checklistHtml(d);
    host.onclick = (ev) => {
      const tile = ev.target.closest('.db-check-tile');
      if (tile) goToDataBookFolder(d.orderId, tile.dataset.key);
    };
  }

  /** Detalhe da OP: busca os dados e desenha o checklist em #hostId. */
  async function renderDataBookChecklist(orderId, hostId) {
    const host = document.getElementById(hostId);
    if (!host) return;
    try {
      const d = await getDataBookChecklist(orderId);
      const now = document.getElementById(hostId);
      if (now !== host) return; // a tela mudou enquanto carregava
      paint(host, d);
    } catch (e) {
      host.innerHTML = '<small class="muted">Não foi possível carregar o checklist do Data Book.</small>';
    }
  }

  /** Tela "Documentos Data Book": desenha a partir do que o laço da tela já calculou (sem novas chamadas). */
  function paintDataBookChecklistFromDom(orderId) {
    const host = document.getElementById('db-check-' + orderId);
    if (!host) return;
    const rows = Array.from(document.querySelectorAll(`#db-cats-${orderId} .databook-doc-category`)).map((sec) => {
      const key = sec.dataset.cat;
      const st = document.getElementById(`db-st-${orderId}-${key}`);
      const manual = sec.querySelectorAll(`#dbdocs-${orderId}-${key} .file-link`).length;
      const linked = sec.querySelectorAll(`#dbauto-${orderId}-${key} .file-link`).length;
      const ok = st ? st.classList.contains('ok') : manual + linked > 0;
      return { key, label: (sec.querySelector('h4')?.textContent || key).trim(), manual, linked, count: manual + linked, ok };
    });
    const sel = document.getElementById('db-model-' + orderId);
    const modelName = sel ? (sel.value || 'padrao') : 'padrao';
    paint(host, summarize(orderId, modelName, rows));
  }

  /** Clique numa pasta: abre "Documentos Data Book", expande a OP e rola até a pasta. */
  async function goToDataBookFolder(orderId, key) {
    const secId = `db-sec-${orderId}-${key}`;
    if (!document.getElementById(secId)) {
      const btn = document.querySelector('.nav-btn[data-view="databookdocs"]');
      if (btn) btn.click();
    }
    let sec = await waitFor(() => document.getElementById(secId));
    if (!sec) {
      if (typeof global.toast === 'function') global.toast('Esta OP não aparece em Documentos Data Book (não iniciada, encerrada ou removida da lista).', false);
      return;
    }
    await sleep(350); // a lista pode ser redesenhada logo após carregar
    sec = document.getElementById(secId) || sec;
    const op = document.getElementById('db-op-' + orderId);
    if (op) op.open = true;
    sec.scrollIntoView({ behavior: 'smooth', block: 'center' });
    sec.classList.add('db-check-flash');
    setTimeout(() => sec.classList.remove('db-check-flash'), 2500);
  }

  Object.assign(global, {
    getDataBookChecklist,
    getDataBookStats,
    renderDataBookChecklist,
    paintDataBookChecklistFromDom,
    goToDataBookFolder,
  });
})(window);
