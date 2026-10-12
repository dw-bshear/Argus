(() => {
  const tabs = [...document.querySelectorAll('[data-settings-tab]')];
  const panels = [...document.querySelectorAll('[data-settings-panel]')];
  function select(id) {
    if (!panels.some(p => p.id === id)) id = 'settings-integration';
    panels.forEach(p => { p.hidden = p.id !== id; p.setAttribute('role', 'tabpanel'); });
    tabs.forEach(t => { const active = t.dataset.settingsTab === id; t.setAttribute('aria-selected', active); t.setAttribute('aria-controls', t.dataset.settingsTab); t.tabIndex = active ? 0 : -1; });
  }
  tabs.forEach((t, i) => {
    t.addEventListener('click', () => { select(t.dataset.settingsTab); history.replaceState(null, '', '#' + t.dataset.settingsTab); });
    t.addEventListener('keydown', e => { let next = i; if(e.key === 'ArrowRight') next = (i + 1) % tabs.length; else if(e.key === 'ArrowLeft') next = (i + tabs.length - 1) % tabs.length; else if(e.key === 'Home') next = 0; else if(e.key === 'End') next = tabs.length - 1; else return; e.preventDefault(); tabs[next].click(); tabs[next].focus(); });
  });
  const target = location.hash.substring(1);
  const initial = document.querySelector('[data-settings-initial-panel]');
  const initialPanel = initial?.dataset.settingsInitialPanel || 'settings-integration';
  select(initial?.dataset.settingsForcePanel === 'true' ? initialPanel : target || (new URLSearchParams(location.search).has('Q') ? 'settings-users' : initialPanel));
  window.addEventListener('hashchange', () => select(location.hash.substring(1)));
  document.getElementById('user-search')?.addEventListener('input', e => {
    const term = e.target.value.toLowerCase(); document.querySelectorAll('[data-user-row]').forEach(row => { row.hidden = !row.textContent.toLowerCase().includes(term); });
  });
})();
