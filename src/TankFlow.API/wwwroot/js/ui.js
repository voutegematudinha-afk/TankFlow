/**
 * TankFlow — Camada de UI
 * Loading, sidebar, modais, toast e estados visuais.
 */
(function (global) {
  'use strict';

  const TOAST_MS = (global.TankFlowConfig && global.TankFlowConfig.TOAST_DURATION_MS) || 3500;

  function setLoading(on) {
    const el = document.getElementById('globalLoading');
    if (!el) return;
    el.classList.toggle('show', !!on);
    // segurança: nunca deixar a tela bloqueada para sempre
    clearTimeout(setLoading._timer);
    if (on) {
      setLoading._timer = setTimeout(() => {
        el.classList.remove('show');
        console.warn('[TankFlow] loading liberado automaticamente após timeout');
      }, 15000);
    }
  }

  function toggleSidebar(force) {
    const sb = document.querySelector('.sidebar');
    const bd = document.getElementById('sidebarBackdrop');
    if (!sb) return;
    const open = typeof force === 'boolean' ? force : !sb.classList.contains('open');
    sb.classList.toggle('open', open);
    bd?.classList.toggle('show', open);
  }

  function closeModal() {
    document.getElementById('modal')?.classList.add('hidden');
    document.getElementById('modalContent')?.classList.remove('modal-preview');
  }

  function toast(msg, ok = true) {
    const t = document.getElementById('toast');
    if (!t) return;
    t.textContent = msg;
    t.className = `toast ${ok ? 'ok' : 'err'}`;
    t.classList.remove('hidden');
    clearTimeout(toast._timer);
    toast._timer = setTimeout(() => t.classList.add('hidden'), TOAST_MS);
  }

  function modalConfirm(message, title = 'Confirmar') {
    return new Promise((resolve) => {
      const mc = document.getElementById('modalContent');
      const modal = document.getElementById('modal');
      if (!mc || !modal) {
        resolve(window.confirm(message));
        return;
      }
      mc.innerHTML = `
        <h2>${title}</h2>
        <p style="margin:12px 0;line-height:1.5">${message}</p>
        <div class="form-actions">
          <button class="btn" id="mc-cancel">Cancelar</button>
          <button class="btn danger" id="mc-ok">Confirmar</button>
        </div>`;
      modal.classList.remove('hidden');
      const done = (v) => {
        modal.classList.add('hidden');
        resolve(v);
      };
      document.getElementById('mc-cancel').onclick = () => done(false);
      document.getElementById('mc-ok').onclick = () => done(true);
    });
  }

  function modalPrompt(message, defaultValue = '') {
    return new Promise((resolve) => {
      const mc = document.getElementById('modalContent');
      const modal = document.getElementById('modal');
      if (!mc || !modal) {
        resolve(window.prompt(message, defaultValue));
        return;
      }
      const safe = (defaultValue || '').replace(/"/g, '&quot;');
      mc.innerHTML = `
        <h2>Informação</h2>
        <p style="margin-bottom:10px">${message}</p>
        <div class="form-group">
          <input id="modal-prompt-input" value="${safe}" />
        </div>
        <div class="form-actions">
          <button class="btn" id="mp-cancel">Cancelar</button>
          <button class="btn primary" id="mp-ok">OK</button>
        </div>`;
      modal.classList.remove('hidden');
      const done = (v) => {
        modal.classList.add('hidden');
        resolve(v);
      };
      document.getElementById('mp-cancel').onclick = () => done(null);
      document.getElementById('mp-ok').onclick = () =>
        done(document.getElementById('modal-prompt-input')?.value ?? '');
      document.getElementById('modal-prompt-input')?.focus();
    });
  }

  Object.assign(global, {
    setLoading,
    toggleSidebar,
    closeModal,
    toast,
    modalConfirm,
    modalPrompt,
  });
})(window);
