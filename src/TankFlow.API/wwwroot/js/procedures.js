/**
 * TankFlow — Aba Procedimentos
 * Cadastro, busca rápida e anexos de procedimentos / instruções de trabalho.
 */
(function (global) {
  'use strict';

  const RECORD_TYPE = 'procedure';
  const ATTACH_CATEGORY = 'procedure-file';

  let _cache = [];

  function esc(v) {
    if (typeof escapeAssetText === 'function') return escapeAssetText(v);
    return String(v ?? '').replace(/[&<>"']/g, (c) => {
      if (c === '&') return '&amp;';
      if (c === '<') return '&lt;';
      if (c === '>') return '&gt;';
      if (c === '"') return '&quot;';
      return '&#39;';
    });
  }

  function canEdit() {
    if (typeof isReadonly === 'function' && isReadonly()) return false;
    const role = (typeof normalizedRole === 'function' ? normalizedRole() : '').toLowerCase();
    return role === 'admin' || role === 'qualidade';
  }

  function statusBadge(status) {
    const s = String(status || 'Vigente');
    const cls =
      s === 'Vigente' ? 'success' :
      s === 'Em revisão' ? 'warning' :
      s === 'Obsoleto' ? 'danger' : '';
    return `<span class="badge ${cls}">${esc(s)}</span>`;
  }

  async function loadProcedures() {
    const host = document.getElementById('proceduresList');
    const stats = document.getElementById('proceduresStats');
    const btnNew = document.getElementById('btnNewProcedure');
    if (btnNew) btnNew.style.display = canEdit() ? '' : 'none';
    if (!host) return;

    host.innerHTML = '<div class="list-item">Carregando procedimentos…</div>';
    try {
      const list = await api(`/api/custom-records/${RECORD_TYPE}`);
      _cache = Array.isArray(list) ? list : [];
      // mais recentes primeiro
      _cache.sort((a, b) => String(b.updatedAt || b.UpdatedAt || '').localeCompare(String(a.updatedAt || a.UpdatedAt || '')));

      if (stats) {
        const total = _cache.length;
        const vigente = _cache.filter((p) => (p.status || p.Status || 'Vigente') === 'Vigente').length;
        const revisao = _cache.filter((p) => (p.status || p.Status) === 'Em revisão').length;
        const obsoleto = _cache.filter((p) => (p.status || p.Status) === 'Obsoleto').length;
        stats.innerHTML = `
          <div class="card"><div class="label">Total</div><div class="value">${total}</div></div>
          <div class="card"><div class="label">Vigentes</div><div class="value">${vigente}</div></div>
          <div class="card"><div class="label">Em revisão</div><div class="value">${revisao}</div></div>
          <div class="card"><div class="label">Obsoletos</div><div class="value">${obsoleto}</div></div>`;
      }

      if (!_cache.length) {
        host.innerHTML = typeof emptyState === 'function'
          ? emptyState('Nenhum procedimento cadastrado', 'Use “+ Novo procedimento” para incluir o primeiro.')
          : '<div class="list-item">Nenhum procedimento cadastrado.</div>';
        return;
      }

      host.innerHTML = _cache.map((p) => renderProcedureCard(p)).join('');
      filterProceduresList();

      // carregar anexos em paralelo
      await Promise.all(
        _cache.map((p) => {
          const id = p.id || p.Id;
          return renderProcedureAttachments(id, `proc-files-${id}`);
        })
      );
    } catch (e) {
      host.innerHTML = `<div class="list-item">Falha ao carregar procedimentos: ${esc(e.message || e)}</div>`;
      if (typeof toast === 'function') toast(e.message || 'Erro ao carregar procedimentos', false);
    }
  }

  function renderProcedureCard(p) {
    const id = p.id || p.Id;
    const code = p.code || p.Code || '';
    const title = p.title || p.Title || 'Sem título';
    const category = p.category || p.Category || 'Geral';
    const revision = p.revision || p.Revision || '—';
    const status = p.status || p.Status || 'Vigente';
    const notes = p.notes || p.Notes || p.description || p.Description || '';
    const updated = p.updatedAt || p.UpdatedAt || p.createdAt || p.CreatedAt || '';
    const searchBlob = [code, title, category, revision, status, notes].join(' ').toLowerCase();

    const actions = canEdit()
      ? `<div class="toolbar" style="margin-top:8px">
          <button class="btn sm" type="button" onclick="openProcedureForm('${id}')">Editar</button>
          <button class="btn sm primary" type="button" onclick="uploadProcedureFile('${id}')">+ Anexar arquivo</button>
          <button class="btn sm danger" type="button" onclick="deleteProcedure('${id}')">Excluir</button>
        </div>`
      : `<div class="toolbar" style="margin-top:8px">
          <button class="btn sm primary" type="button" onclick="uploadProcedureFile('${id}')" ${canEdit() ? '' : 'style="display:none"'}>+ Anexar</button>
        </div>`;

    return `
      <details class="list-item asset-record procedure-card" data-search="${esc(searchBlob)}" data-category="${esc(category)}" data-status="${esc(status)}" id="procedure-${id}">
        <summary>
          <strong>${esc(code ? code + ' — ' : '')}${esc(title)}</strong>
          <span>${esc(category)} · Rev. ${esc(revision)} · ${statusBadge(status)}</span>
        </summary>
        <div class="asset-record-body">
          ${notes ? `<p class="muted" style="margin:8px 0;white-space:pre-wrap">${esc(notes)}</p>` : '<p class="muted" style="margin:8px 0">Sem descrição.</p>'}
          <div class="muted" style="font-size:12px;margin-bottom:6px">Atualizado: ${typeof formatDateTime === 'function' ? formatDateTime(updated) : esc(updated || '—')}</div>
          ${actions}
          <div id="proc-files-${id}" class="sublist">Carregando anexos…</div>
        </div>
      </details>`;
  }

  function filterProceduresList() {
    const q = (document.getElementById('proceduresSearch')?.value || '').toLowerCase().trim();
    const cat = document.getElementById('proceduresCategoryFilter')?.value || '';
    const st = document.getElementById('proceduresStatusFilter')?.value || '';
    const host = document.getElementById('proceduresList');
    if (!host) return;

    let visible = 0;
    host.querySelectorAll('.procedure-card').forEach((el) => {
      const text = (el.getAttribute('data-search') || el.textContent || '').toLowerCase();
      const matchQ = !q || text.includes(q);
      const matchC = !cat || (el.getAttribute('data-category') || '') === cat;
      const matchS = !st || (el.getAttribute('data-status') || '') === st;
      const show = matchQ && matchC && matchS;
      el.style.display = show ? '' : 'none';
      if (show) visible++;
    });

    // feedback quando filtro zera a lista
    let empty = host.querySelector('.procedures-filter-empty');
    if (visible === 0 && _cache.length) {
      if (!empty) {
        empty = document.createElement('div');
        empty.className = 'list-item procedures-filter-empty';
        empty.textContent = 'Nenhum procedimento corresponde à busca/filtros.';
        host.appendChild(empty);
      }
      empty.style.display = '';
    } else if (empty) {
      empty.style.display = 'none';
    }
  }

  function findProcedure(id) {
    return _cache.find((p) => String(p.id || p.Id) === String(id));
  }

  function openProcedureForm(id) {
    if (!canEdit()) {
      if (typeof toast === 'function') toast('Seu perfil não pode cadastrar/editar procedimentos.', false);
      return;
    }
    const existing = id ? findProcedure(id) : null;
    const isEdit = !!existing;
    const code = existing ? (existing.code || existing.Code || '') : '';
    const title = existing ? (existing.title || existing.Title || '') : '';
    const category = existing ? (existing.category || existing.Category || 'Geral') : 'Geral';
    const revision = existing ? (existing.revision || existing.Revision || '00') : '00';
    const status = existing ? (existing.status || existing.Status || 'Vigente') : 'Vigente';
    const notes = existing ? (existing.notes || existing.Notes || existing.description || existing.Description || '') : '';

    const cats = ['Soldagem', 'Inspeção', 'NDT', 'Pintura', 'Montagem', 'Segurança', 'Qualidade', 'Geral'];
    const statuses = ['Vigente', 'Em revisão', 'Obsoleto'];

    const mc = document.getElementById('modalContent');
    const modal = document.getElementById('modal');
    if (!mc || !modal) return;

    mc.innerHTML = `
      <h2>${isEdit ? 'Editar procedimento' : 'Novo procedimento'}</h2>
      <div class="form-group"><label>Código</label><input id="proc-code" placeholder="Ex: IT-SOL-001" value="${esc(code)}" /></div>
      <div class="form-group"><label>Título</label><input id="proc-title" placeholder="Nome do procedimento" value="${esc(title)}" /></div>
      <div class="form-group"><label>Categoria</label>
        <select id="proc-category">${cats.map((c) => `<option value="${c}" ${c === category ? 'selected' : ''}>${c}</option>`).join('')}</select>
      </div>
      <div class="form-group"><label>Revisão</label><input id="proc-revision" placeholder="00" value="${esc(revision)}" /></div>
      <div class="form-group"><label>Status</label>
        <select id="proc-status">${statuses.map((s) => `<option value="${s}" ${s === status ? 'selected' : ''}>${s}</option>`).join('')}</select>
      </div>
      <div class="form-group"><label>Descrição / observações</label><textarea id="proc-notes" rows="4" placeholder="Resumo, aplicação, referências…">${esc(notes)}</textarea></div>
      <div class="form-actions">
        <button class="btn" type="button" onclick="closeModal()">Cancelar</button>
        <button class="btn primary" type="button" onclick="saveProcedure('${isEdit ? id : ''}')">Salvar</button>
      </div>`;
    modal.classList.remove('hidden');
    document.getElementById('proc-code')?.focus();
  }

  async function saveProcedure(id) {
    if (!canEdit()) return;
    const code = (document.getElementById('proc-code')?.value || '').trim();
    const title = (document.getElementById('proc-title')?.value || '').trim();
    const category = document.getElementById('proc-category')?.value || 'Geral';
    const revision = (document.getElementById('proc-revision')?.value || '').trim() || '00';
    const status = document.getElementById('proc-status')?.value || 'Vigente';
    const notes = (document.getElementById('proc-notes')?.value || '').trim();

    if (!title) {
      toast('Informe o título do procedimento.', false);
      return;
    }

    const body = {
      id: id || (typeof crypto !== 'undefined' && crypto.randomUUID ? crypto.randomUUID() : String(Date.now())),
      code,
      title,
      category,
      revision,
      status,
      notes,
      updatedAt: new Date().toISOString(),
    };

    try {
      setLoading(true);
      await api(`/api/custom-records/${RECORD_TYPE}`, {
        method: 'POST',
        body: JSON.stringify(body),
      });
      closeModal();
      toast(id ? 'Procedimento atualizado' : 'Procedimento cadastrado');
      if (typeof logAudit === 'function') logAudit(id ? 'procedimento_editado' : 'procedimento_criado', null, code || title);
      await loadProcedures();
    } catch (e) {
      toast(e.message || 'Erro ao salvar', false);
    } finally {
      setLoading(false);
    }
  }

  async function deleteProcedure(id) {
    if (!canEdit()) return;
    const p = findProcedure(id);
    const label = p ? `${p.code || ''} ${p.title || ''}`.trim() : id;
    if (!(await modalConfirm(`Excluir o procedimento "${label}"? Esta ação não remove automaticamente os anexos do disco.`, 'Excluir procedimento'))) return;
    try {
      setLoading(true);
      await api(`/api/custom-records/${RECORD_TYPE}/${id}`, { method: 'DELETE' });
      toast('Procedimento excluído');
      if (typeof logAudit === 'function') logAudit('procedimento_excluido', null, label);
      await loadProcedures();
    } catch (e) {
      // alguns backends usam POST com flag; tentar fallback de "soft" se DELETE falhar
      try {
        await api(`/api/custom-records/${RECORD_TYPE}`, {
          method: 'POST',
          body: JSON.stringify({ id, _deleted: true, status: 'Obsoleto', title: (p && p.title) || 'Removido', updatedAt: new Date().toISOString() }),
        });
        toast('Procedimento marcado como obsoleto');
        await loadProcedures();
      } catch (e2) {
        toast(e.message || e2.message || 'Erro ao excluir', false);
      }
    } finally {
      setLoading(false);
    }
  }

  function uploadProcedureFile(id) {
    if (!canEdit()) {
      toast('Seu perfil não pode anexar arquivos em procedimentos.', false);
      return;
    }
    const input = document.createElement('input');
    input.type = 'file';
    input.multiple = true;
    input.accept = '.pdf,.doc,.docx,.xls,.xlsx,.jpg,.jpeg,.png,.txt';
    input.onchange = async () => {
      if (!input.files?.length) return;
      try {
        setLoading(true);
        for (const file of input.files) {
          await uploadFile(RECORD_TYPE, id, ATTACH_CATEGORY, file);
        }
        toast('Arquivo(s) anexado(s)');
        if (typeof logAudit === 'function') logAudit('procedimento_anexo', null, id);
        await renderProcedureAttachments(id, `proc-files-${id}`);
      } catch (e) {
        toast(e.message || 'Falha no upload', false);
      } finally {
        setLoading(false);
      }
    };
    input.click();
  }

  async function renderProcedureAttachments(recordId, targetId) {
    const el = document.getElementById(targetId);
    if (!el) return;
    try {
      const files = await api(`/api/attachments/${RECORD_TYPE}/${recordId}?category=${ATTACH_CATEGORY}`);
      const list = Array.isArray(files) ? files : [];
      if (!list.length) {
        el.innerHTML = '<div class="muted" style="padding:6px 0">Nenhum arquivo anexado.</div>';
        return;
      }
      el.innerHTML = list
        .map((f) => {
          const fid = f.id || f.Id;
          const name = f.fileName || f.FileName || f.name || f.Name || 'arquivo';
          const url = f.url || f.Url || `#`;
          const ctype = f.contentType || f.ContentType || '';
          const safeName = String(name).replace(/\\/g, '\\\\').replace(/'/g, "\\'");
          const delBtn = canEdit()
            ? `<button class="btn sm danger" type="button" onclick="deleteAttachment('${fid}')">Remover</button>`
            : '';
          return `<div class="list-item sub-item" style="display:flex;justify-content:space-between;gap:8px;align-items:center">
            <a class="file-link" href="${esc(url)}" target="_blank" rel="noopener"
               onclick="event.preventDefault();if(typeof previewAttachment==='function')previewAttachment('${esc(url)}','${safeName}','${esc(ctype)}');else window.open('${esc(url)}','_blank')">${esc(name)}</a>
            <span style="display:flex;gap:6px">${delBtn}</span>
          </div>`;
        })
        .join('');
    } catch (e) {
      el.innerHTML = `<div class="muted">Não foi possível listar anexos (${esc(e.message || e)}).</div>`;
    }
  }

  // exports globais (onclick no HTML)
  Object.assign(global, {
    loadProcedures,
    filterProceduresList,
    openProcedureForm,
    saveProcedure,
    deleteProcedure,
    uploadProcedureFile,
    renderProcedureAttachments,
  });
})(window);
