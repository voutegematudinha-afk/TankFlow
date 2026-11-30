/**
 * TankFlow — Cliente HTTP
 * Wrapper de fetch com sessão, modo leitura e auditoria.
 */
(function (global) {
  'use strict';

  async function api(path, options = {}) {
    if (typeof global.isReadonly === 'function' && global.isReadonly()) {
      const mth = String((options && options.method) || 'GET').toUpperCase();
      if (mth !== 'GET' && mth !== 'HEAD') {
        global.toast?.('Modo somente leitura: alterações bloqueadas.', false);
        throw new Error('Somente leitura');
      }
    }

    const session = (typeof global.getSession === 'function' && global.getSession()) || {};
    const headers = {
      'Content-Type': 'application/json',
      ...(options.headers || {}),
    };
    if (session.token) headers['X-TankFlow-Session'] = session.token;

    const res = await fetch(`${global.API}${path}`, { ...options, headers });

    if (res.status === 401 && path !== '/api/auth/login') {
      global.clearSession?.();
      document.getElementById('loginGate')?.classList.remove('hidden');
      throw new Error('Sessão expirada. Faça login novamente.');
    }

    if (res.status === 403) {
      const msg = await res.text().catch(() => 'Acesso negado');
      global.toast?.(msg || 'Acesso negado', false);
      throw new Error(msg || 'Acesso negado');
    }

    if (!res.ok) {
      let message = `Erro ${res.status}`;
      try {
        const data = await res.json();
        message = data.message || data.title || message;
      } catch {
        try {
          message = (await res.text()) || message;
        } catch { /* ignore */ }
      }
      throw new Error(message);
    }

    if (res.status === 204) return null;
    const ct = res.headers.get('content-type') || '';
    if (ct.includes('application/json')) return res.json();
    return res.text();
  }

  async function logAudit(action, orderId, detail) {
    try {
      const s = (typeof global.getSession === 'function' && global.getSession()) || {};
      await api('/api/custom-records/audit-log', {
        method: 'POST',
        body: JSON.stringify({
          id: crypto.randomUUID(),
          parentId: orderId || 'system',
          action: action || 'evento',
          detail: detail || '',
          user: s.user || 'anon',
          role: s.role || '',
          at: new Date().toISOString(),
        }),
      });
    } catch (e) {
      console.warn('audit', e);
    }
  }

  Object.assign(global, { api, logAudit });
})(window);
