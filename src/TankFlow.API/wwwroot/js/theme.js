(() => {
  const root = document.documentElement;
  const key = 'tankflow-theme';
  try { if (localStorage.getItem(key) === 'light') root.dataset.theme = 'light'; } catch {}
  document.addEventListener('DOMContentLoaded', () => {
    const button = document.getElementById('themeToggle');
    const update = () => {
      const light = root.dataset.theme === 'light';
      button.textContent = light ? 'Tema escuro' : 'Tema claro';
    };
    button.addEventListener('click', () => {
      root.dataset.theme = root.dataset.theme === 'light' ? 'dark' : 'light';
      try { localStorage.setItem(key, root.dataset.theme); } catch {}
      update();
    });
    update();
  });
})();
