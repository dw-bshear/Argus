(() => {
  const tabs = [...document.querySelectorAll('[data-settings-tab]')];
  const panels = [...document.querySelectorAll('[data-settings-panel]')];
  function select(id) {
    // Old bookmarks now open the Directory section inside General.
    if (id === 'settings-directory') id = 'settings-general';
    if (!panels.some(p => p.id === id)) id = 'settings-general';
    panels.forEach(p => { p.hidden = p.id !== id; p.setAttribute('role', 'tabpanel'); });
    tabs.forEach(t => { const active = t.dataset.settingsTab === id; t.setAttribute('aria-selected', active); t.setAttribute('aria-controls', t.dataset.settingsTab); t.tabIndex = active ? 0 : -1; });
  }
  tabs.forEach((t, i) => {
    t.addEventListener('click', () => { select(t.dataset.settingsTab); history.replaceState(null, '', '#' + t.dataset.settingsTab); });
    t.addEventListener('keydown', e => { let next = i; if(e.key === 'ArrowRight') next = (i + 1) % tabs.length; else if(e.key === 'ArrowLeft') next = (i + tabs.length - 1) % tabs.length; else if(e.key === 'Home') next = 0; else if(e.key === 'End') next = tabs.length - 1; else return; e.preventDefault(); tabs[next].click(); tabs[next].focus(); });
  });
  const target = location.hash.substring(1);
  const initial = document.querySelector('[data-settings-initial-panel]');
  const initialPanel = initial?.dataset.settingsInitialPanel || 'settings-general';
  const query = new URLSearchParams(location.search);
  const hasUserFilters = ['Q', 'UserRole', 'UserSource', 'UserStatus'].some(key => query.has(key));
  select(initial?.dataset.settingsForcePanel === 'true' ? initialPanel : target || (hasUserFilters ? 'settings-users' : initialPanel));
  window.addEventListener('hashchange', () => select(location.hash.substring(1)));

  const databaseAuthentication = document.getElementById('database-authentication');
  function updateDatabaseAuthentication() {
    const integrated = databaseAuthentication?.value === 'Windows';
    document.querySelectorAll('[data-sql-credential]').forEach(label => {
      label.hidden = integrated;
      label.querySelectorAll('input').forEach(input => { input.disabled = integrated; });
    });
    document.querySelectorAll('[data-windows-sql-help]').forEach(help => { help.hidden = !integrated; });
  }
  databaseAuthentication?.addEventListener('change', updateDatabaseAuthentication);
  updateDatabaseAuthentication();
  document.getElementById('directory-configuration')?.addEventListener('invalid', event => {
    const details = event.target.closest('details');
    if (details) details.open = true;
  }, true);

  const createButton = document.getElementById('create-local-user-toggle');
  const createForm = document.getElementById('create-local-user');
  if (createButton && createForm) {
    // Progressive enhancement: without JS the form remains visible and usable.
    createButton.hidden = false;
    createForm.hidden = createForm.dataset.createOpen !== 'true';
    createButton.setAttribute('aria-expanded', !createForm.hidden);
    createButton.addEventListener('click', () => {
      createForm.hidden = !createForm.hidden;
      createButton.setAttribute('aria-expanded', !createForm.hidden);
      if (!createForm.hidden) createForm.querySelector('input:not([type="hidden"])')?.focus();
    });
  }

  const search = document.getElementById('user-search');
  const role = document.getElementById('user-role');
  const source = document.getElementById('user-source');
  const status = document.getElementById('user-status');
  function filterUsers() {
    const term = (search?.value || '').trim().toLowerCase();
    document.querySelectorAll('[data-user-row]').forEach(row => {
      row.hidden = !row.dataset.userSearch.toLowerCase().includes(term)
        || !!(role?.value && row.dataset.userRole !== role.value)
        || !!(source?.value && row.dataset.userSource !== source.value)
        || !!(status?.value && row.dataset.userStatus !== status.value);
    });
  }
  search?.addEventListener('input', filterUsers);
  [role, source, status].forEach(control => control?.addEventListener('change', () => {
    filterUsers();
    // Reload from the server so filters also find accounts beyond the 500-row cap.
    control.form.requestSubmit();
  }));
  filterUsers();
})();
