/**
 * TankFlow — Autenticação e sessão
 * Login, logout, perfil somente-leitura e troca de senha.
 */
(function (global) {
  'use strict';

  const AUTH_KEY = global.TF_AUTH_KEY || 'tankflow_session_v1';

  function getSession() {
    try {
      return JSON.parse(localStorage.getItem(AUTH_KEY) || 'null');
    } catch {
      return null;
    }
  }

  function setSession(s) {
    localStorage.setItem(AUTH_KEY, JSON.stringify(s));
  }

  function clearSession() {
    localStorage.removeItem(AUTH_KEY);
  }

  function isReadonly() {
    const s = getSession();
    if (!s) return false;
    const role = String(s.role || '').toLowerCase();
    return role === 'leitura' || role === 'auditor' || role === 'readonly' || role === 'read';
  }

  function assertCanWrite() {
    if (isReadonly()) {
      if (typeof global.toast === 'function') {
        global.toast('Modo somente leitura: esta ação não é permitida.', false);
      }
      return false;
    }
    return true;
  }

  function applyReadonlyMode(readonly) {
    const banner = document.getElementById('readonlyBanner');
    if (banner) banner.classList.toggle('show', !!readonly);
    document.body.classList.toggle('readonly-mode', !!readonly);
    document.querySelectorAll(
      'button.btn.primary, button.btn.danger, button.btn.success, [data-write-only]'
    ).forEach((btn) => {
      if (readonly) {
        btn.setAttribute('data-was-disabled', btn.disabled ? '1' : '0');
        btn.disabled = true;
      } else if (btn.getAttribute('data-was-disabled') === '0') {
        btn.disabled = false;
      }
    });
  }

  function requireAuth() {
    const s = getSession();
    if (!s) {
      document.getElementById('loginGate')?.classList.remove('hidden');
      return false;
    }
    document.getElementById('loginGate')?.classList.add('hidden');
    const chip = document.getElementById('userChip');
    if (chip) chip.innerHTML = `<strong>${s.user}</strong> · ${s.role}`;
    const side = document.getElementById('sidebarUser');
    if (side) side.textContent = `${s.user} (${s.role})`;
    applyReadonlyMode(isReadonly());
    return true;
  }

  function openChangePassword() {
    if (isReadonly()) {
      global.toast?.('Modo leitura: troca de senha do auditor não é necessária por aqui.', false);
      return;
    }
    const s = getSession();
    const mc = document.getElementById('modalContent');
    if (!mc) return;
    mc.innerHTML = `
      <h2>Alterar senha</h2>
      <p class="muted">Usuário: <strong>${s?.user || ''}</strong></p>
      <div class="form-group"><label>Senha atual</label><input type="password" id="cp-current" autocomplete="off" /></div>
      <div class="form-group"><label>Nova senha</label><input type="password" id="cp-new" autocomplete="off" /></div>
      <div class="form-group"><label>Confirmar nova senha</label><input type="password" id="cp-new2" autocomplete="off" /></div>
      <div class="form-actions">
        <button class="btn" onclick="closeModal()">Cancelar</button>
        <button class="btn primary" onclick="submitChangePassword()">Salvar senha</button>
      </div>`;
    document.getElementById('modal')?.classList.remove('hidden');
  }

  async function submitChangePassword() {
    const s = getSession();
    const currentPassword = document.getElementById('cp-current')?.value || '';
    const newPassword = document.getElementById('cp-new')?.value || '';
    const new2 = document.getElementById('cp-new2')?.value || '';
    if (!currentPassword || !newPassword) {
      global.toast?.('Preencha todos os campos', false);
      return;
    }
    if (newPassword !== new2) {
      global.toast?.('A confirmação não confere', false);
      return;
    }
    if (newPassword.length < 6) {
      global.toast?.('Nova senha: mínimo 6 caracteres', false);
      return;
    }
    try {
      global.setLoading?.(true);
      const res = await fetch(global.API + '/api/auth/change-password', {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          'X-TankFlow-Session': s.token || '',
        },
        body: JSON.stringify({
          username: s.user,
          currentPassword,
          newPassword,
        }),
      });
      const data = await res.json().catch(() => ({}));
      if (!res.ok) {
        global.toast?.(data.message || 'Não foi possível alterar a senha', false);
        return;
      }
      global.closeModal?.();
      clearSession();
      document.getElementById('loginGate')?.classList.remove('hidden');
      const loginUser = document.getElementById('loginUser');
      const loginPass = document.getElementById('loginPass');
      if (loginUser) loginUser.value = s.user || '';
      if (loginPass) loginPass.value = '';
      global.toast?.('Senha alterada. Entre novamente com a nova senha.');
    } catch (e) {
      global.toast?.(e.message || String(e), false);
    } finally {
      global.setLoading?.(false);
    }
  }

  function doLogin() {
    const user = (document.getElementById('loginUser')?.value || '').trim();
    const pass = document.getElementById('loginPass')?.value || '';
    const err = document.getElementById('loginError');
    if (!user) {
      if (err) err.textContent = 'Informe o usuário.';
      return;
    }
    if (!pass) {
      if (err) err.textContent = 'Informe a senha.';
      return;
    }
    (async () => {
      try {
        global.setLoading?.(true);
        const res = await fetch(global.API + '/api/auth/login', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ username: user, password: pass }),
        });
        const raw = await res.text();
        let data = {};
        try { data = JSON.parse(raw); } catch { data = { message: raw }; }
        if (!res.ok) {
          if (err) err.textContent = data.message || (res.status === 429 ? 'Muitas tentativas de login. Aguarde alguns minutos.' : 'Usuário ou senha inválidos.');
          return;
        }
        const role = data.role || 'Admin';
        setSession({
          user: data.username || user,
          role,
          token: data.token || data.session || '',
          at: Date.now(),
        });
        if (err) err.textContent = '';
        requireAuth();
        if (typeof global.refreshAll === 'function') global.refreshAll();
        global.toast?.('Bem-vindo, ' + (data.username || user));
      } catch (e) {
        if (err) err.textContent = e.message || String(e);
      } finally {
        global.setLoading?.(false);
      }
    })();
  }

  async function logoutTankFlow() {
    const s = getSession();
    try {
      if (s?.token) {
        await fetch(global.API + '/api/auth/logout', {
          method: 'POST',
          headers: { 'X-TankFlow-Session': s.token },
        }).catch(() => {});
      }
    } finally {
      clearSession();
      document.getElementById('loginGate')?.classList.remove('hidden');
      const chip = document.getElementById('userChip');
      if (chip) chip.innerHTML = '';
      global.toast?.('Sessão encerrada.');
    }
  }

  Object.assign(global, {
    getSession,
    setSession,
    clearSession,
    isReadonly,
    assertCanWrite,
    applyReadonlyMode,
    requireAuth,
    openChangePassword,
    submitChangePassword,
    doLogin,
    logoutTankFlow,
  });
})(window);
