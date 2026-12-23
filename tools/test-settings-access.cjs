// Execute the shipped controller against a minimal DOM (no packages required).
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const script = fs.readFileSync(require('node:path').join(__dirname, '../Argus.Web/wwwroot/js/settings-access.js'), 'utf8');
function element(extra = {}) {
  return Object.assign({ hidden: false, attrs: {}, dataset: {}, events: {}, value: '', setAttribute(k,v) { this.attrs[k] = String(v); }, addEventListener(k,f) { this.events[k] = f; }, focus() { this.focused = true; }, click() { this.events.click?.(); } }, extra);
}
function fixture(hash = '', initial = 'settings-general', force = false, open = false, query = '') {
  const panels = ['general','dashboards','maps','integration','users'].map(n => element({ id: 'settings-' + n }));
  const tabs = panels.map(p => element({ dataset: { settingsTab: p.id } }));
  const controls = Object.fromEntries(['user-search','user-role','user-source','user-status'].map(id => [id,element()]));
  const input = element(); const form = element({ dataset: { createOpen: String(open) }, querySelector: () => input });
  const button = element({ hidden: true });
  controls['create-local-user'] = form; controls['create-local-user-toggle'] = button;
  controls['database-authentication'] = element({value:'Sql'});
  const sqlInputs = [element(),element()];
  const sqlLabels = sqlInputs.map(input=>element({querySelectorAll:()=>[input]}));
  const windowsSqlHelp = element();
  let submitted = 0;
  const search = element({ requestSubmit() { submitted++; } });
  const rows = [
    element({ textContent: 'Alice Edit Reset password', dataset: { userSearch: 'alice alice@example.test', userRole: '1', userSource: 'Local', userStatus: 'Active' } }),
    element({ textContent: 'Bob Edit Reset password', dataset: { userSearch: 'bob bob@example.test', userRole: '2', userSource: 'Directory', userStatus: 'Disabled' } }),
    element({ textContent: 'Carol Edit Reset password', dataset: { userSearch: 'carol carol@example.test', userRole: '2', userSource: 'Local', userStatus: 'Active' } })
  ];
  controls['user-search'].form = search;
  ['user-role','user-source','user-status'].forEach(id => controls[id].form = search);
  const initialNode = element({ dataset: { settingsInitialPanel: initial, settingsForcePanel: String(force) } });
  const document = { querySelectorAll(s) { return s === '[data-settings-tab]' ? tabs : s === '[data-settings-panel]' ? panels : s === '[data-user-row]' ? rows : s === '[data-sql-credential]' ? sqlLabels : s === '[data-windows-sql-help]' ? [windowsSqlHelp] : []; }, querySelector(s) { return s === '[data-settings-initial-panel]' ? initialNode : s === '.user-search' ? search : null; }, getElementById: id => controls[id] };
  const location = new URL('http://localhost/Admin/Settings' + query + hash); const events = {};
  const history = { replaceState(a,b,url) { location.href = new URL(url, location).href; } };
  vm.runInNewContext(script, { document, location, history, URLSearchParams, window: { addEventListener(k,v) { events[k] = v; } } });
  return { panels,tabs,controls,button,form,input,rows,events,location,sqlInputs,sqlLabels,windowsSqlHelp, submitted: () => submitted, visible: () => panels.filter(p => !p.hidden).map(p => p.id) };
}
const tests = {
  'gMSA uses the Windows mode and never enables SQL credential submission'() {
    const f=fixture(); const auth=f.controls['database-authentication'];
    assert.equal(f.windowsSqlHelp.hidden,true);
    assert.ok(f.sqlLabels.every(label=>!label.hidden)); assert.ok(f.sqlInputs.every(input=>!input.disabled));
    auth.value='Windows'; auth.events.change();
    assert.equal(f.windowsSqlHelp.hidden,false);
    assert.ok(f.sqlLabels.every(label=>label.hidden)); assert.ok(f.sqlInputs.every(input=>input.disabled));
    auth.value='Sql'; auth.events.change();
    assert.equal(f.windowsSqlHelp.hidden,true);
    assert.ok(f.sqlLabels.every(label=>!label.hidden)); assert.ok(f.sqlInputs.every(input=>!input.disabled));
  },
  'legacy directory hash selects General on load and hashchange'() {
    const f = fixture('#settings-directory'); assert.deepEqual(f.visible(), ['settings-general']);
    f.location.hash = '#settings-users'; f.events.hashchange(); assert.deepEqual(f.visible(), ['settings-users']);
    f.location.hash = '#settings-directory'; f.events.hashchange(); assert.deepEqual(f.visible(), ['settings-general']);
  },
  'validation forces General despite stale hash'() { assert.deepEqual(fixture('#settings-users', 'settings-general', true).visible(), ['settings-general']); },
  'monitoring tabs select exactly their own panel on load and click'() {
    for (const panel of ['settings-dashboards','settings-maps']) {
      const f=fixture('#'+panel); assert.deepEqual(f.visible(),[panel]);
      const tab=f.tabs.find(t=>t.dataset.settingsTab===panel); tab.click();
      assert.deepEqual(f.visible(),[panel]); assert.equal(f.location.hash,'#'+panel);
    }
  },
  'monitoring validation overrides stale hashes and user filters'() {
    for (const panel of ['settings-dashboards','settings-maps'])
      assert.deepEqual(fixture('#settings-general',panel,true,false,'?Q=admin').visible(),[panel]);
  },
  'filter query opens Users without fragment'() { assert.deepEqual(fixture('', 'settings-integration', false, false, '?UserRole=2').visible(), ['settings-users']); },
  'create disclosure toggles and focuses its first field'() {
    const f = fixture('#settings-users'); assert.equal(f.button.hidden, false); assert.equal(f.form.hidden, true); assert.equal(f.button.attrs['aria-expanded'], 'false');
    f.button.click(); assert.equal(f.form.hidden, false); assert.equal(f.button.attrs['aria-expanded'], 'true'); assert.ok(f.input.focused);
    f.button.click(); assert.equal(f.form.hidden, true);
  },
  'create errors keep disclosure expanded'() { const f = fixture('#settings-users', 'settings-users', true, true); assert.equal(f.form.hidden, false); assert.equal(f.button.attrs['aria-expanded'], 'true'); },
  'search combines exact role source status without action text matches'() {
    const f = fixture('#settings-users'); const c = f.controls;
    c['user-role'].value = '2'; c['user-source'].value = 'Directory'; c['user-status'].value = 'Disabled'; c['user-search'].value = ' BOB@EXAMPLE.TEST ';
    c['user-search'].events.input({target:c['user-search']}); assert.deepEqual(f.rows.map(r=>r.hidden), [true,false,true]);
    c['user-search'].value = 'Reset password'; c['user-search'].events.input({target:c['user-search']}); assert.ok(f.rows.every(r=>r.hidden));
    c['user-search'].value = ''; c['user-source'].value = ''; c['user-status'].value = ''; c['user-role'].events.change();
    assert.deepEqual(f.rows.map(r=>r.hidden), [true,false,false]); assert.equal(f.submitted(), 1, 'dropdown changes reload server-filtered results before cap');
  },
  'tabs retain roving focus and keyboard access'() { const f=fixture(); let prevented=false; f.tabs[0].events.keydown({key:'End', preventDefault(){prevented=true;}}); assert.ok(prevented); assert.deepEqual(f.visible(), ['settings-users']); assert.equal(f.tabs[4].attrs['aria-selected'], 'true'); assert.ok(f.tabs[4].focused); }
};
let failures=0;
for (const [name,test] of Object.entries(tests)) { try { test(); console.log('PASS',name); } catch(e) { failures++; console.error('FAIL',name, e.message); } }
assert.equal(failures,0, `${failures} settings controller tests failed`);
