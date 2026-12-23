const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const path = require('node:path');
const source = fs.readFileSync(path.join(__dirname, '../Argus.Web/wwwroot/js/monitoring-views.js'), 'utf8');
const controls = {
  enabled: { checked: true }, bannerText: { value: '<img src=x onerror=alert(1)>' },
  background: { value: 'red' }, foreground: { value: 'white' },
  bannerMode: { value: 'override' }
};
const preview = { textContent: '', className: '' };
const events = {};
const form = {
  dataset: { defaultText: 'GLOBAL', defaultEnabled: 'true', defaultBackground: 'green', defaultForeground: 'white' },
  querySelector(selector) {
    if (selector === '[data-banner-preview]') return preview;
    if (selector === '[data-banner-mode]') return controls.bannerMode;
    return controls[selector.match(/name="([^"]+)"/)[1]];
  },
  addEventListener(name, fn) { events[name] = fn; }
};
vm.runInNewContext(source, { document: { querySelectorAll: selector => selector === '[data-banner-form]' ? [form] : [] } });
assert.equal(preview.textContent, '<img src=x onerror=alert(1)>', 'Preview writes text, not HTML');
assert.ok(preview.className.includes('bg-red fg-white'));
controls.enabled.checked = false; events.change();
assert.equal(preview.textContent, 'Banner disabled');
controls.bannerMode.value = 'inherit'; events.change();
assert.equal(preview.textContent, 'GLOBAL', 'Inherited preview shows actual saved global marking');
assert.ok(preview.className.includes('bg-green fg-white'));
controls.bannerMode.value = 'override'; controls.enabled.checked = true;
controls.background.value = 'red evil-class'; controls.foreground.value = 'style=oops'; events.input();
assert.ok(preview.className.includes('bg-blue fg-white'));
assert.ok(!preview.className.includes('evil'));
console.log('PASS banner controller: live text/color/off/inherit preview and class allowlist');

function locationForm(allLocations) {
  const listeners = {};
  const all = {
    checked: allLocations, attributes: {},
    addEventListener(name, handler) { listeners[name] = handler; },
    setAttribute(name, value) { this.attributes[name] = value; }
  };
  const checkboxes = [{checked:true,disabled:false},{checked:false,disabled:false},{checked:true,disabled:false}];
  const picker = {hidden:false,checkboxes};
  return {
    all, picker,
    querySelector(selector) { return selector === '[name="allLocations"]' ? all : selector === '[data-location-picker]' ? picker : null; },
    change(checked) { all.checked = checked; listeners.change(); }
  };
}
const allLocationsForm = locationForm(true);
const selectedLocationsForm = locationForm(false);
vm.runInNewContext(source, {document:{querySelectorAll: selector => selector === '[data-location-form]' ? [allLocationsForm,selectedLocationsForm] : []}});
assert.equal(allLocationsForm.picker.hidden,true,'All locations hides the picker on initial load');
assert.equal(selectedLocationsForm.picker.hidden,false,'A saved custom selection is visible initially');
assert.equal(allLocationsForm.all.attributes['aria-expanded'],'false');
assert.equal(selectedLocationsForm.all.attributes['aria-expanded'],'true');
allLocationsForm.change(false);
assert.equal(allLocationsForm.picker.hidden,false,'Unchecking all locations shows checkboxes');
allLocationsForm.change(true);
assert.equal(allLocationsForm.picker.hidden,true,'Checking all locations hides the whole picker');
assert.equal(selectedLocationsForm.picker.hidden,false,'Editors toggle independently');
allLocationsForm.change(false);
assert.deepEqual(allLocationsForm.picker.checkboxes,[{checked:true,disabled:false},{checked:false,disabled:false},{checked:true,disabled:false}], 'Toggling preserves selections and submission');
console.log('PASS dashboard location picker: initial state, visibility toggles, editor isolation and selection preservation');

function viewForm(value) {
  const listeners = {};
  const select = {value, addEventListener(name, handler) { listeners[name] = handler; }};
  return {
    select, listeners, submissions: [],
    querySelector(selector) { return selector === 'select[name="view"]' ? select : null; },
    requestSubmit() { this.submissions.push(select.value); }
  };
}
const dashboardSelector = viewForm('default-dashboard');
const otherDashboardSelector = viewForm('another-dashboard');
const manualMapSelector = viewForm('default-map');
vm.runInNewContext(source, {document:{querySelectorAll: selector => selector === '[data-auto-open="true"]' ? [dashboardSelector, otherDashboardSelector] : []}});
assert.equal(typeof dashboardSelector.listeners.change, 'function', 'Changing the Dashboard selection must open it');
assert.deepEqual(dashboardSelector.submissions, [], 'Initial rendering must not navigate');
dashboardSelector.select.value = 'operations-dashboard';
dashboardSelector.listeners.change();
assert.deepEqual(dashboardSelector.submissions, ['operations-dashboard'], 'One change submits the selected stable view ID once');
dashboardSelector.select.value = 'default-dashboard';
dashboardSelector.listeners.change();
assert.deepEqual(dashboardSelector.submissions, ['operations-dashboard', 'default-dashboard']);
assert.deepEqual(otherDashboardSelector.submissions, [], 'Selectors are independent');
assert.deepEqual(manualMapSelector.listeners, {}, 'Map retains manual selection');
console.log('PASS Dashboard selector: change submits current view once, no initial navigation, isolated from Map');
