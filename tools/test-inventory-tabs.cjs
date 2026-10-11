// Executes the shipped tab controller against a minimal DOM contract.
// This is a JS interaction test, not a substitute for a real browser audit.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const path = require('node:path');
const scriptPath = path.join(__dirname, '../Argus.Web/wwwroot/js/inventory-tabs.js');
assert.ok(fs.existsSync(scriptPath), 'Dedicated inventory tab controller must exist');
const script = fs.readFileSync(scriptPath, 'utf8');

function fixture(url = 'http://localhost/Inventory', selected = 'locations') {
    const events = {};
    let focused = null;
    const panels = Object.fromEntries(['locations', 'nodes'].map(name => [`inventory-${name}`, { id: `inventory-${name}`, hidden: name !== selected }]));
    const buttons = ['locations', 'nodes'].map(name => ({
        dataset: { inventoryTab: name },
        attrs: { 'aria-selected': String(name === selected), 'aria-controls': `inventory-${name}` },
        tabIndex: name === selected ? 0 : -1,
        events: {},
        getAttribute(key) { return this.attrs[key]; },
        setAttribute(key, value) { this.attrs[key] = value; },
        addEventListener(name, action) { this.events[name] = action; },
        focus() { focused = name; }
    }));
    const workspace = { querySelectorAll: () => buttons };
    const location = new URL(url);
    const document = {
        documentElement: { dataset: { inventoryPending: 'true' } },
        querySelector: () => workspace,
        getElementById: id => panels[id]
    };
    const history = { replaceState(state, title, value) { const next = new URL(value, location); location.href = next.href; } };
    const window = { location, history, addEventListener: (name, action) => { events[name] = action; } };
    vm.runInNewContext(script, { document, window, URL, history, location });
    const visible = () => Object.values(panels).filter(panel => !panel.hidden).map(panel => panel.id);
    function expect(name) {
        assert.deepEqual(visible(), [`inventory-${name}`]);
        buttons.forEach(button => {
            assert.equal(button.attrs['aria-selected'], String(button.dataset.inventoryTab === name));
            assert.equal(button.tabIndex, button.dataset.inventoryTab === name ? 0 : -1);
        });
        assert.equal(document.documentElement.dataset.inventoryPending, undefined);
    }
    function key(index, key) {
        let prevented = false;
        buttons[index].events.keydown({ key, preventDefault() { prevented = true; } });
        assert.ok(prevented, key);
    }
    return { buttons, panels, events, location, expect, key, focused: () => focused };
}
let f = fixture(); f.expect('locations');
f.buttons[1].events.click(); f.expect('nodes');
assert.equal(f.location.searchParams.get('tab'), 'nodes');
assert.equal(f.location.hash, '#inventory-nodes');
f.key(1, 'ArrowRight'); f.expect('locations'); assert.equal(f.focused(), 'locations');
f.key(0, 'ArrowLeft'); f.expect('nodes');
f.key(1, 'Home'); f.expect('locations');
f.key(0, 'End'); f.expect('nodes');
f = fixture('http://localhost/Inventory?tab=nodes', 'nodes'); f.expect('nodes');
f = fixture('http://localhost/Inventory#inventory-nodes'); f.expect('nodes');
f = fixture('http://localhost/Inventory#nodes'); f.expect('nodes');
f = fixture('http://localhost/Inventory?tab=invalid#bad'); f.expect('locations');
f = fixture('http://localhost/Inventory?handler=Assign&tab=locations', 'nodes'); f.expect('nodes');
f.location.hash = '#inventory-locations'; f.events.hashchange(); f.expect('locations');
f.location.hash = ''; f.location.search = '?tab=nodes'; f.events.popstate(); f.expect('nodes');
console.log('PASS inventory tab controller: visibility, ARIA, roving focus, click, arrows, Home/End, query/hash/history, validation fallback');
