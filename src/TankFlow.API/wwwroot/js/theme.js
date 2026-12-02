(() => {
  const root = document.documentElement;
  const key = 'tankflow-theme';
  try { if (localStorage.getItem(key) === 'light') root.dataset.theme = 'light'; } catch {}
  document.addEventListener('DOMContentLoaded', () => {
    const button = document.getElementById('themeToggle');
    const update = () => {
      const light = root.dataset.theme === 'light';
      const label = light ? 'Ativar tema escuro' : 'Ativar tema claro';
      button.setAttribute('aria-label', label);
      button.title = label;
    };
    button.addEventListener('click', () => {
      root.dataset.theme = root.dataset.theme === 'light' ? 'dark' : 'light';
      try { localStorage.setItem(key, root.dataset.theme); } catch {}
      update();
    });
    update();
  });
})();
