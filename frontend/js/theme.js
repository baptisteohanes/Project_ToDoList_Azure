// Classic script, loaded before first paint so the page does not flash in the wrong theme.
(() => {
  const dark = matchMedia('(prefers-color-scheme: dark)');
  const apply = () => {
    const choice = localStorage.getItem('todo.theme') ?? 'system';
    document.documentElement.dataset.theme = choice === 'system' ? (dark.matches ? 'dark' : 'light') : choice;
  };
  dark.addEventListener('change', apply);
  addEventListener('themechange', apply);
  apply();
})();
