(() => {
    'use strict';
    const workspace = document.querySelector('[data-inventory-tabs]');
    if (!workspace) return;
    const tabs = Array.from(workspace.querySelectorAll('[role="tab"]'));
    const valid = name => tabs.some(tab => tab.dataset.inventoryTab === name);
    const initial = tabs.find(tab => tab.getAttribute('aria-selected') === 'true')?.dataset.inventoryTab || 'locations';

    function fromUrl() {
        const url = new URL(window.location.href);
        const hash = url.hash.slice(1).replace(/^inventory-/, '');
        if (valid(hash)) return hash;
        // A validation response's server-selected panel takes precedence over a
        // forged/stale tab query on a handler URL.
        const query = url.searchParams.get('tab');
        return !url.searchParams.has('handler') && valid(query) ? query : initial;
    }

    function activate(name, updateUrl = false, focus = false) {
        tabs.forEach(tab => {
            const selected = tab.dataset.inventoryTab === name;
            tab.setAttribute('aria-selected', String(selected));
            tab.tabIndex = selected ? 0 : -1;
            document.getElementById(tab.getAttribute('aria-controls')).hidden = !selected;
            if (selected && focus) tab.focus();
        });
        if (updateUrl) {
            const url = new URL(window.location.href);
            url.searchParams.set('tab', name);
            url.searchParams.delete('handler');
            url.hash = `inventory-${name}`;
            // No location.hash assignment: preserve viewport position.
            window.history.replaceState(null, '', url);
        }
        delete document.documentElement.dataset.inventoryPending;
    }

    tabs.forEach((tab, index) => {
        tab.addEventListener('click', () => activate(tab.dataset.inventoryTab, true));
        tab.addEventListener('keydown', event => {
            let target;
            switch (event.key) {
                case 'ArrowLeft': target = (index + tabs.length - 1) % tabs.length; break;
                case 'ArrowRight': target = (index + 1) % tabs.length; break;
                case 'Home': target = 0; break;
                case 'End': target = tabs.length - 1; break;
                default: return;
            }
            event.preventDefault();
            activate(tabs[target].dataset.inventoryTab, true, true);
        });
    });
    window.addEventListener('hashchange', () => activate(fromUrl()));
    window.addEventListener('popstate', () => activate(fromUrl()));
    activate(fromUrl());
})();
